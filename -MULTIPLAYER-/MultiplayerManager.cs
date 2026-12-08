using System;
using System.Collections;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

public class MultiplayerManager : MonoBehaviour {
    public PlayerProfileManager Profile { get; } = new PlayerProfileManager();
    private const string XpProperty = "totalXp";

    private PlayerProperty PartyXp() => new PlayerProperty(
        Profile.TotalXp.ToString(System.Globalization.CultureInfo.InvariantCulture), VisibilityPropertyOptions.Member);

    private async void PublishProfileXp() {
        var session = currentSession;
        if(session == null || !Profile.IsLoaded) return;
        try {
            var xp = PartyXp();
            if(session.CurrentPlayer.Properties.TryGetValue(XpProperty, out var old) && old.Value == xp.Value) return;
            session.CurrentPlayer.SetProperty(XpProperty, xp);
            await session.SaveCurrentPlayerDataAsync();
            OnPartyChanged?.Invoke();
        } catch(Exception error) {
            Debug.LogWarning($"Could not publish party XP: {error.Message}");
        }
    }

    private const string ReadyProperty = "ready";
    private const string SelectedMapProperty = "selectedMap";
    private const string MatchStateProperty = "matchState";
    private const string PreparedProperty = "preparedForMatch";
    private bool preparingForMatch;
    private bool suppressMatchPreparationUntilHubState;
    public bool IsMatchTransitioning { get; private set; }
    public static MultiplayerManager Instance { get; private set; }

    [Header("Scenes")]
    public string gameSceneName;
    public string hubSceneName = "Hub 1";

    [Header("Session")]
    [SerializeField] private int maxPlayers = 4;

    private ISession currentSession;
    private Task servicesInitializationTask;
    private NetworkManager subscribedNetworkManager;
    private bool returningToHub;
    private bool rebalancingPartyHost;

    public string multiplayerJoinCode;
    public string authenticatedPlayerName { get; private set; }
    public ISession CurrentSession => currentSession;
    public bool HasParty => currentSession != null;
    public bool IsPartyHost => currentSession != null && currentSession.IsHost;
    public bool IsReady => currentSession != null &&
        currentSession.CurrentPlayer.Properties.TryGetValue(ReadyProperty, out var readyProperty) &&
        readyProperty.Value == "true";
    public string SelectedPartyMap => currentSession != null &&
        currentSession.Properties.TryGetValue(SelectedMapProperty, out var mapProperty) ? mapProperty.Value : null;
    public bool CanHostStartMatch => IsPartyHost && !string.IsNullOrWhiteSpace(SelectedPartyMap) &&
        currentSession.PlayerCount > 0 && currentSession.Players.Count > 0 &&
        currentSession.Players.All(IsPlayerReady);

    private string latestUpdateMessageStored;
    [HideInInspector] public string latestUpdateMessage {
        get => latestUpdateMessageStored;
        set {
            if(latestUpdateMessageStored == value) return;

            latestUpdateMessageStored = value;
            OnStringChanged?.Invoke(latestUpdateMessageStored);
        }
    }

    public event Action<string> OnStringChanged;
    public event Action OnPartyChanged;

    [SerializeField] SceneLoader sceneLoaderScript;

    private void SubscribeToPartyChanges() {
        if(currentSession == null) return;
        currentSession.PlayerPropertiesChanged += HandlePartyChanged;
        currentSession.PlayerJoined += HandlePlayerJoined;
        currentSession.PlayerHasLeft += HandlePlayerLeft;
        currentSession.SessionHostChanged += HandleSessionHostChanged;
        currentSession.SessionPropertiesChanged += HandleMatchStateChanged;
        OnPartyChanged?.Invoke();
    }

    private void UnsubscribeFromPartyChanges() {
        if(currentSession == null) return;
        currentSession.PlayerPropertiesChanged -= HandlePartyChanged;
        currentSession.PlayerJoined -= HandlePlayerJoined;
        currentSession.PlayerHasLeft -= HandlePlayerLeft;
        currentSession.SessionHostChanged -= HandleSessionHostChanged;
        currentSession.SessionPropertiesChanged -= HandleMatchStateChanged;
    }

    private void HandlePartyChanged() => OnPartyChanged?.Invoke();
    private void HandlePlayerJoined(string playerId) => OnPartyChanged?.Invoke();
    private void HandlePlayerLeft(string playerId) {
        OnPartyChanged?.Invoke();
    }

    private void HandleSessionHostChanged(string playerId) {
        OnPartyChanged?.Invoke();
        if((SceneManager.GetActiveScene().name != hubSceneName || IsMatchTransitioning ||
            (IsPartyHost && currentSession.Properties.TryGetValue(MatchStateProperty, out var state) &&
             state.Value != "Hub")) && !returningToHub) {
            latestUpdateMessage = "Party host left the match. Returning to the hub.";
            ReturnToHub();
        } else if(IsPartyHost) {
            RebalancePartyHost();
        }
    }

    private static int PartyLevel(IReadOnlyPlayer player) =>
        player.Properties.TryGetValue(XpProperty, out var value) &&
        int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int xp) && xp >= 0
            ? PlayerProfileManager.LevelFor(xp) : 0;

    private string PreferredHostId(bool excludingLocalPlayer) {
        if(currentSession == null) return null;
        return currentSession.Players
            .Where(player => !excludingLocalPlayer || player.Id != currentSession.CurrentPlayer.Id)
            .OrderByDescending(PartyLevel)
            .ThenBy(player => player.Id, StringComparer.Ordinal)
            .Select(player => player.Id)
            .FirstOrDefault();
    }

    // The Lobby service chooses a replacement after an unexpected disconnect.
    // Its choice can then transfer the party to the highest-level survivor.
    private async void RebalancePartyHost() {
        if(rebalancingPartyHost || !IsPartyHost || returningToHub) return;
        rebalancingPartyHost = true;
        ISession session = currentSession;
        try {
            await session.RefreshAsync();
            if(currentSession != session || !session.IsHost) return;
            string preferredId = PreferredHostId(false);
            if(string.IsNullOrEmpty(preferredId) || preferredId == session.CurrentPlayer.Id) return;
            IHostSession host = session.AsHost();
            host.Host = preferredId;
            await host.SavePropertiesAsync();
            latestUpdateMessage = "Party host transferred to the highest-level player.";
            OnPartyChanged?.Invoke();
        } catch(Exception error) {
            Debug.LogWarning($"Could not rebalance party host: {error.Message}");
        } finally {
            rebalancingPartyHost = false;
        }
    }

    private bool IsPlayerPrepared(IReadOnlyPlayer player) =>
        player.Properties.TryGetValue(PreparedProperty, out var value) && value.Value == "true";

    private void HandleMatchStateChanged() {
        OnPartyChanged?.Invoke();
        if(currentSession == null || currentSession.IsHost ||
           !currentSession.Properties.TryGetValue(MatchStateProperty, out var state)) return;

        if(suppressMatchPreparationUntilHubState) {
            if(state.Value == "Hub") {
                suppressMatchPreparationUntilHubState = false;
                preparingForMatch = false;
                IsMatchTransitioning = false;
                Debug.Log("Party state returned to Hub; client can prepare for a future match.");
            }
            return;
        }

        if(state.Value == "Preparing") PrepareForPartyMatch();
    }

    private bool IsPlayerReady(IReadOnlyPlayer player) =>
        player.Properties.TryGetValue(ReadyProperty, out var ready) && ready.Value == "true";

    private void Awake() {
        if(Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        Profile.Changed += PublishProfileXp;
        servicesInitializationTask = InitializeServices();
    }

    private async Task InitializeServices() {
        try {
            await Unity.Services.Core.UnityServices.InitializeAsync();
            latestUpdateMessage = "Unity Services initialized.";
            Debug.Log(latestUpdateMessage);

            if(!Unity.Services.Authentication.AuthenticationService.Instance.IsSignedIn) {
                await Unity.Services.Authentication.AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            authenticatedPlayerName = await Unity.Services.Authentication.AuthenticationService.Instance.GetPlayerNameAsync(false);

            try { await Profile.LoadAsync(); Profile.RetryPendingRewards(); }
            catch(Exception error) { Debug.LogWarning($"Profile load failed. Party entry will retry: {error.Message}"); }

            latestUpdateMessage = "Signed in to Unity Services.";
            Debug.Log(latestUpdateMessage);
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to initialize Unity Services: {e.Message}";
            Debug.LogError(e);
            throw;
        }
    }

    private async Task EnsureServicesInitialized() {
        if(servicesInitializationTask == null) {
            throw new InvalidOperationException("Unity Services initialization has not started.");
        }

        await servicesInitializationTask;
    }

    /// <summary>
    /// Starts a one-player Netcode host for this player's personal hub.
    /// This uses the local transport and does not create a Relay allocation.
    /// </summary>
    public async Task<bool> StartLocalHubNetworkAsync() {
        NetworkManager networkManager = NetworkManager.Singleton;
        if(networkManager == null) {
            latestUpdateMessage = "Cannot start the personal hub: NetworkManager is missing.";
            Debug.LogError(latestUpdateMessage);
            return false;
        }

        SubscribeToNetworkCallbacks(networkManager);

        // IsHost remains true during part of shutdown. It is not evidence of a
        // usable hub host until the previous network has completely stopped.
        if(networkManager.ShutdownInProgress)
            await ShutdownClientNetworkAndWait(networkManager);

        if(networkManager.IsHost) {
            await WaitForLocalHubPlayerAsync(networkManager);
            latestUpdateMessage = "Personal hub network is already running.";
            return true;
        }

        if(networkManager.IsListening) {
            Debug.LogWarning("NetworkManager is still listening as a non-host client in Hub1. Shutting it down before starting the personal hub host.");
            bool wasReturningToHub = returningToHub;
            returningToHub = true;
            try {
                await ShutdownClientNetworkAndWait(networkManager);
            }
            finally {
                returningToHub = wasReturningToHub;
            }
        }

        if(!networkManager.StartHost()) {
            latestUpdateMessage = "Failed to start the personal hub network.";
            Debug.LogError(latestUpdateMessage);
            return false;
        }

        await WaitForLocalHubPlayerAsync(networkManager);
        latestUpdateMessage = "Personal hub is running locally.";
        Debug.Log($"{latestUpdateMessage} LocalClientId={networkManager.LocalClientId}, IsHost={networkManager.IsHost}.");
        return true;
    }

    private async Task WaitForLocalHubPlayerAsync(NetworkManager networkManager) {
        float timeoutAt = Time.realtimeSinceStartup + 10f;
        while(networkManager != null && networkManager.IsHost && !networkManager.ShutdownInProgress) {
            NetworkObject player = networkManager.LocalClient.PlayerObject;
            if(player != null && player.IsSpawned) return;
            if(Time.realtimeSinceStartup >= timeoutAt) break;
            await Task.Delay(25);
        }
        throw new InvalidOperationException("Personal hub network did not produce a spawned local player.");
    }

    public void StopLocalHubNetwork() {
        NetworkManager networkManager = NetworkManager.Singleton;
        if(networkManager == null || !networkManager.IsListening) return;

        networkManager.Shutdown();
        latestUpdateMessage = "Personal hub network stopped.";
    }

    private void SubscribeToNetworkCallbacks(NetworkManager networkManager) {
        if(subscribedNetworkManager == networkManager) return;

        if(subscribedNetworkManager != null) {
            subscribedNetworkManager.OnClientDisconnectCallback -= OnClientDisconnect;
        }

        subscribedNetworkManager = networkManager;
        subscribedNetworkManager.OnClientDisconnectCallback += OnClientDisconnect;
    }

    // ============================================================
    // PARTY SESSION
    // ============================================================

    /// <summary>
    /// Creates the persistent party session without starting Relay.
    /// Relay is started later when the party is ready to enter a match.
    /// </summary>
    public async void CreateGame() {
        try {
            await EnsureServicesInitialized();

            if(string.IsNullOrWhiteSpace(authenticatedPlayerName)) {
                latestUpdateMessage = "Choose a player name before creating a party.";
                return;
            }

            if(currentSession != null) {
                latestUpdateMessage = "You are already in a party.";
                return;
            }

            var options = new SessionOptions {
                MaxPlayers = maxPlayers,
                Type = "CursebreakersParty"
            }.WithPlayerName(VisibilityPropertyOptions.Member);

            await Profile.LoadAsync();
            options.PlayerProperties[XpProperty] = PartyXp();
            currentSession = await MultiplayerService.Instance.CreateSessionAsync(options);
            SubscribeToPartyChanges();
            multiplayerJoinCode = currentSession.Code;
            latestUpdateMessage = $"Party created. Join code: {currentSession.Code}";
            Debug.Log(latestUpdateMessage);
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to create party: {e.Message}";
            Debug.LogError(e);
        }
    }

    public async void JoinGame(string joinCode) {
        try {
            await EnsureServicesInitialized();

            if(string.IsNullOrWhiteSpace(authenticatedPlayerName)) {
                latestUpdateMessage = "Choose a player name before joining a party.";
                return;
            }

            if(currentSession != null) {
                latestUpdateMessage = "Leave your current party before joining another.";
                return;
            }

            joinCode = joinCode.Trim().ToUpperInvariant();
            var joinOptions = new JoinSessionOptions().WithPlayerName(VisibilityPropertyOptions.Member);
            await Profile.LoadAsync();
            joinOptions.PlayerProperties[XpProperty] = PartyXp();
            currentSession = await MultiplayerService.Instance.JoinSessionByCodeAsync(joinCode, joinOptions);
            SubscribeToPartyChanges();
            multiplayerJoinCode = currentSession.Code;
            latestUpdateMessage = $"Joined party {currentSession.Id}.";
            Debug.Log(latestUpdateMessage);
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to join party: {e.Message}";
            Debug.LogError(e);
        }
    }

    public async Task<string> SetPlayerNameAsync(string requestedName) {
        await EnsureServicesInitialized();
        if(string.IsNullOrWhiteSpace(requestedName) || requestedName.Any(char.IsWhiteSpace))
            throw new ArgumentException("Player names cannot contain spaces or be empty.");

        authenticatedPlayerName = await Unity.Services.Authentication.AuthenticationService.Instance
            .UpdatePlayerNameAsync(requestedName.Trim());
        latestUpdateMessage = $"Player name set to {authenticatedPlayerName}.";
        return authenticatedPlayerName;
    }

    /// <summary>Sets this player's ready state in the shared party session.</summary>
    public async void ToggleReady() {
        if(currentSession == null) {
            latestUpdateMessage = "Create or join a party first.";
            return;
        }

        try {
            bool newReadyState = !IsReady;
            currentSession.CurrentPlayer.SetProperty(
                ReadyProperty,
                new PlayerProperty(newReadyState ? "true" : "false", VisibilityPropertyOptions.Member));
            await currentSession.SaveCurrentPlayerDataAsync();
            latestUpdateMessage = newReadyState ? "You are ready." : "You are not ready.";
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to update ready status: {e.Message}";
            Debug.LogError(e);
        }
    }

    /// <summary>Only the party host may choose the map for the next match.</summary>
    public async void SetSelectedPartyMap(string sceneName) {
        if(!IsPartyHost) {
            latestUpdateMessage = "Only the party host can choose the match map.";
            return;
        }
        if(string.IsNullOrWhiteSpace(sceneName)) return;

        try {
            gameSceneName = sceneName;
            IHostSession hostSession = currentSession.AsHost();
            hostSession.SetProperty(SelectedMapProperty,
                new SessionProperty(sceneName, VisibilityPropertyOptions.Member));
            await hostSession.SavePropertiesAsync();
            latestUpdateMessage = $"Match map selected: {sceneName}. Party members must ready up.";
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to share the selected map: {e.Message}";
            Debug.LogError(e);
        }
    }

    /// <summary>Validates readiness and begins the coordinated party network transition.</summary>
    public async void StartPartyMatch() {
        if(!IsPartyHost) { latestUpdateMessage = "Only the party host can start the match."; return; }
        if(!CanHostStartMatch) { latestUpdateMessage = "Select a map and wait for every party member to ready up."; return; }
        if(preparingForMatch) return;

        try {
            IHostSession hostSession = currentSession.AsHost();
            IsMatchTransitioning = true;
            hostSession.SetProperty(MatchStateProperty, new SessionProperty("Preparing", VisibilityPropertyOptions.Member));
            await hostSession.SavePropertiesAsync();
            PrepareForPartyMatch();
            latestUpdateMessage = "Party is preparing to enter the match.";
        }
        catch(Exception e) {
            latestUpdateMessage = $"Could not start the match: {e.Message}";
            Debug.LogError(e);
        }
    }

    private async void PrepareForPartyMatch() {
        if(preparingForMatch || currentSession == null) return;
        preparingForMatch = true;
        IsMatchTransitioning = true;
        try {
            StopLocalHubNetwork();
            currentSession.CurrentPlayer.SetProperty(PreparedProperty,
                new PlayerProperty("true", VisibilityPropertyOptions.Member));
            await currentSession.SaveCurrentPlayerDataAsync();

            if(suppressMatchPreparationUntilHubState || returningToHub) return;

            if(!currentSession.IsHost) {
                latestUpdateMessage = "Waiting for the party host to connect the match.";
                return;
            }

            latestUpdateMessage = "Waiting for party members to prepare...";
            float timeoutAt = Time.realtimeSinceStartup + 30f;
            while(Time.realtimeSinceStartup < timeoutAt && currentSession.Players.Any(p => !IsPlayerPrepared(p)))
                await Task.Delay(200);

            if(suppressMatchPreparationUntilHubState || returningToHub) return;

            if(currentSession.Players.Any(p => !IsPlayerPrepared(p))) {
                latestUpdateMessage = "Match launch timed out while waiting for party members.";
                preparingForMatch = false;
                IsMatchTransitioning = false;
                await StartLocalHubNetworkAsync();
                return;
            }

            latestUpdateMessage = "Connecting party through Relay...";
            await currentSession.AsHost().Network.StartRelayNetworkAsync(new RelayNetworkOptions());
            await WaitForNetworkClientsAsync(currentSession.PlayerCount, 30f);

            NetworkManager networkManager = NetworkManager.Singleton;
            if(networkManager == null || networkManager.SceneManager == null)
                throw new InvalidOperationException("Netcode scene management is unavailable after Relay startup.");

            var result = networkManager.SceneManager.LoadScene(SelectedPartyMap, LoadSceneMode.Single);
            if(result != SceneEventProgressStatus.Started)
                throw new InvalidOperationException($"Network scene load could not start: {result}.");
            else
                sceneLoaderScript.StartLoadingScreen();

            latestUpdateMessage = $"Loading {SelectedPartyMap} for the party.";
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to launch party match: {e.Message}";
            Debug.LogError(e);
            preparingForMatch = false;
            sceneLoaderScript.CancelLoadingScreen();
        }
    }

    private async Task WaitForNetworkClientsAsync(int expectedPlayers, float timeoutSeconds) {
        float timeoutAt = Time.realtimeSinceStartup + timeoutSeconds;
        while(Time.realtimeSinceStartup < timeoutAt) {
            NetworkManager networkManager = NetworkManager.Singleton;
            if(networkManager != null && networkManager.IsServer && networkManager.ConnectedClientsIds.Count >= expectedPlayers)
                return;
            await Task.Delay(200);
        }
        throw new TimeoutException("Timed out waiting for all party members to connect to Relay.");
    }

    /// <summary>Returns a simple roster for the existing party panel, without avatars.</summary>
    public string GetPartyStatusText() {
        if(currentSession == null) return "Not in a party.";

        var lines = new System.Text.StringBuilder();
        lines.AppendLine($"Party code: {currentSession.Code}");
        for(int i = 0; i < currentSession.Players.Count; i++) {
            var player = currentSession.Players[i];
            bool ready = IsPlayerReady(player);
            string playerName = player.GetPlayerName();
            if(string.IsNullOrWhiteSpace(playerName)) playerName = $"Player {i + 1}";
            bool isLocalPlayer = player.Id == currentSession.CurrentPlayer.Id;
            string level = player.Properties.TryGetValue(XpProperty, out var value) &&
                int.TryParse(value.Value, out int xp) && xp >= 0 ? $" · Lv. {PlayerProfileManager.LevelFor(xp)}" : "";
            lines.AppendLine($"{playerName}{level}{(isLocalPlayer ? " (You)" : "")} — {(ready ? "Ready" : "Not Ready")}");
        }
        if(!string.IsNullOrWhiteSpace(SelectedPartyMap)) lines.AppendLine($"Map: {SelectedPartyMap}");
        return lines.ToString();
    }

    public async Task LeavePartyAsync() {
        if(currentSession == null) return;

        UnsubscribeFromPartyChanges();
        // Transfer the lobby before leaving so a normal Quit does not rely on
        // the service's arbitrary automatic replacement selection.
        if(currentSession.IsHost) {
            string successor = PreferredHostId(true);
            if(!string.IsNullOrEmpty(successor)) {
                try {
                    IHostSession host = currentSession.AsHost();
                    host.Host = successor;
                    await host.SavePropertiesAsync();
                } catch(Exception error) {
                    Debug.LogWarning($"Could not transfer host before leaving: {error.Message}");
                }
            }
        }

        await currentSession.LeaveAsync();
        currentSession = null;
        multiplayerJoinCode = null;
        OnPartyChanged?.Invoke();
        latestUpdateMessage = "Left party.";
    }

    // ============================================================
    // MATCH EXIT / GAME EXIT
    // ============================================================

    /// <summary>
    /// Returns from a match while retaining party membership.
    /// The host stops Relay; party clients observe the session network stop.
    /// </summary>
    public void LeaveGame() {
        ReturnToHub();
    }

    private async Task ResetMatchTransitionStateAsync() {
        preparingForMatch = false;
        IsMatchTransitioning = false;
        if(currentSession == null) return;

        currentSession.CurrentPlayer.SetProperty(PreparedProperty,
            new PlayerProperty("false", VisibilityPropertyOptions.Member));
        await currentSession.SaveCurrentPlayerDataAsync();

        if(currentSession.IsHost) {
            IHostSession hostSession = currentSession.AsHost();
            hostSession.SetProperty(MatchStateProperty, new SessionProperty("Hub", VisibilityPropertyOptions.Member));
            await hostSession.SavePropertiesAsync();
        }
    }

    public async void ExitGame() {
        try {
            if(currentSession != null && currentSession.IsHost &&
               currentSession.Network.State == NetworkState.Started) {
                try { await currentSession.AsHost().Network.StopNetworkAsync(); }
                catch(Exception error) { Debug.LogWarning($"Could not stop match network on quit: {error.Message}"); }
            }
            await LeavePartyAsync();
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to leave party: {e.Message}";
            Debug.LogError(e);
        }

        if(NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening) {
            NetworkManager.Singleton.Shutdown();
        }

        Application.Quit();
    }

    private void OnClientDisconnect(ulong clientId) {
        NetworkManager networkManager = NetworkManager.Singleton;
        if(networkManager == null || networkManager.IsServer || returningToHub) return;

        if(clientId == networkManager.LocalClientId) {
            ReturnToHub();
        }
    }

    private async void ReturnToHub() {
        if(returningToHub) return;
        returningToHub = true;
        suppressMatchPreparationUntilHubState = true;

        await Task.Yield();
        try {
            Cursor.lockState = CursorLockMode.None;
            if(currentSession != null && currentSession.IsHost &&
                NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer &&
                currentSession.Network.State == NetworkState.Started) {
                await currentSession.AsHost().Network.StopNetworkAsync();
            }
            try { await ResetMatchTransitionStateAsync(); }
            catch(Exception error) {
                Debug.LogWarning($"Could not reset party match state during hub recovery: {error.Message}");
            }
            if(currentSession == null || currentSession.IsHost ||
               (currentSession.Properties.TryGetValue(MatchStateProperty, out var hubState) &&
                hubState.Value == "Hub"))
                suppressMatchPreparationUntilHubState = false;

            // Both host and clients must finish shutdown before HubManager can
            // start a new host and spawn the personal hub's player.
            NetworkManager networkManager = NetworkManager.Singleton;
            if(networkManager != null) {
                await ShutdownClientNetworkAndWait(networkManager);
            }

            SceneManager.LoadScene(hubSceneName);
        }
        catch(Exception e) {
            latestUpdateMessage = $"Failed to return to the personal hub: {e.Message}";
            Debug.LogError(e);
        }
        finally {
            returningToHub = false;
            if(IsPartyHost) RebalancePartyHost();
        }
    }

    private async Task ShutdownClientNetworkAndWait(NetworkManager networkManager) {
        if(networkManager == null) return;
        if(!networkManager.ShutdownInProgress &&
            (networkManager.IsListening || networkManager.IsClient || networkManager.IsServer))
            networkManager.Shutdown();

        // NGO 1.12 invokes OnClientStopped before clearing its roles and finishing
        // cleanup. Poll on later Unity frames instead of resuming inside that event.
        float timeoutAt = Time.realtimeSinceStartup + 10f;
        while(networkManager != null && (networkManager.ShutdownInProgress ||
            networkManager.IsListening || networkManager.IsClient || networkManager.IsServer)) {
            if(Time.realtimeSinceStartup >= timeoutAt)
                throw new TimeoutException("Timed out waiting for the match NetworkManager to fully stop before loading the hub.");
            await Task.Delay(25);
        }
        Debug.Log("NetworkManager fully stopped; safe to start the personal hub host.");
    }

    private void OnDestroy() {
        Profile.Changed -= PublishProfileXp;
        if(subscribedNetworkManager != null) {
            subscribedNetworkManager.OnClientDisconnectCallback -= OnClientDisconnect;
        }

        if(Instance == this) Instance = null;
    }
}
