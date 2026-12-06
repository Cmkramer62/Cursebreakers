using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Audio;
using Unity.Netcode;
using Dissonance;

public class Death : NetworkBehaviour {

    private const string LivingVoiceRoom = "Living";
    private const string AfterlifeVoiceRoom = "Ghost";

    // Listen for lives on the CurseGameManagerClient.cs or UIManager.cs. Act accordingly upon life loss or gain for UI.
    public NetworkVariable<int> lives = new NetworkVariable<int>(3);
    public NetworkVariable<bool> afterlifePlayer = new NetworkVariable<bool>(false);

    public GameObject playerController, jumpscareObject, fulgorJumpscare, cameraParent, jumpscareAngel, handObjectParent, ghostShadow, playerDeadBodyPrefab;
    [SerializeField] private GameObject[] jumpscareGhost;
    public int jumpscareGhostBodyIndex = -1;
    public AudioSource threeDimAudioSource, twoDimAudioSource, musicSourceA, musicSourceB, channelSourceThreeDim;
    public AudioClip jumpscareClip, fulgorJumpscareClip, hitDamageClip, afterlifeAClip, afterlifeBClip, transitionClip;
    public AudioClip[] stingerClips;
    public float scareVolume = 1.0f;

    public bool allowDeath = true;

    //[HideInInspector]
    //public GameObject realGhostChild, realGhost, jumpscareChildObject, deathUI;

    public SaveDataHandler saveSystem;
    public AudioMixer masterMixer;

    [SerializeField] private SkinnedMeshRenderer[] bodyMeshes;
    [SerializeField] private MeshRenderer halo;
    [SerializeField] private Material normalBodyAMat, normalBodyBMat, ghostBodyMat, haloNormalMat;
    [SerializeField] private Light jumpscareLight;
    public Animator playerArmsAnimator;
  //  public bool reviving = false;
    public GameObject playerDeadBody;
    public float returnDuration = 4f;
    private AudioClip storedClipA, storedClipB;
    private float storedVolumeA, storedVolumeB;

    public bool channelingLife = false, channelingDone = false;
    public float lifeChannelAmount, lifeChannelRecoveryRate, lifeChannelDuration;

    public PurificationManager purificationManagerScript;
    private int lastStoredTool = 0;
    private Coroutine voiceRoomBindingRoutine;
    private Coroutine jumpscareRoutine;
    private float normalJumpscareLightIntensity;
    private NetworkVariable<NetworkObjectReference> deadBodyReference =
        new NetworkVariable<NetworkObjectReference>(new NetworkObjectReference((NetworkObject)null));

    public override void OnNetworkSpawn() {        
        afterlifePlayer.OnValueChanged += OnAfterlifeChanged;
        lives.OnValueChanged += OnLifeChanged;

        // Dissonance's broadcast and receipt triggers are shared scene components.
        // Initialize this client's voice room from its own synchronized afterlife state.
        if(IsOwner) {
            normalJumpscareLightIntensity = jumpscareLight.intensity;
            SetVoiceRoom(afterlifePlayer.Value);
        }

        StartCoroutine(FindClientGameManager());
    }

    public override void OnNetworkDespawn() {
        afterlifePlayer.OnValueChanged -= OnAfterlifeChanged;
        lives.OnValueChanged -= OnLifeChanged;
        StopAllCoroutines();
        voiceRoomBindingRoutine = null;
        jumpscareRoutine = null;
        if(IsServer && playerDeadBody != null) {
            NetworkObject body = playerDeadBody.GetComponent<NetworkObject>();
            if(body.IsSpawned) body.Despawn();
        }
        base.OnNetworkDespawn();
    }

    // The OnNetworkSpawn occurs before the scene has fully loaded. So we wait until it has, and find what we need.
    private IEnumerator FindClientGameManager() {
        CurseGameManagerClient clientCG = FindAnyObjectByType<CurseGameManagerClient>();
        while(clientCG == null) {
            clientCG = FindAnyObjectByType<CurseGameManagerClient>();
            yield return null;
        }

        musicSourceA = clientCG.musicSource;
        musicSourceB = clientCG.musicAlternate;
    }

    private void Update() {
        ChannelUpdate(); // always?
    }

    // Called from inside this.Update();
    // Any changes here must be mirrored in the UIManager version.
    private void ChannelUpdate() {
        if(channelingLife && !channelingDone) lifeChannelAmount -= 1 * Time.deltaTime;
        else lifeChannelAmount = Mathf.Clamp(lifeChannelAmount += lifeChannelRecoveryRate * Time.deltaTime, 0, lifeChannelDuration);

        if(lifeChannelAmount <= 0) {
            channelingDone = true;
            // probably hide the UI now.
            //source.PlayOneShot(breathClip);
        }
        if(lifeChannelAmount == lifeChannelDuration) {
            channelingDone = false;
        }
    }

    #region AFTERLIFE
    public void OnAfterlifeChanged(bool oldValue, bool newValue) {
        // Every client observes every player's NetworkVariable. Only the local player's
        // state should change this client's shared Dissonance room membership.
        if(IsOwner) SetVoiceRoom(newValue);

        playerArmsAnimator.SetBool("Afterlife", newValue);

        GetComponentInChildren<PlayerMovement>().GetComponentInChildren<GroundChecker>().afterlife = newValue;
        GetComponentInChildren<PlayerMovement>().GetComponentInChildren<GroundChecker>().UpdateClips();
    }

    private void OnLifeChanged(int valueOld, int valueNew) {
        if(!IsOwner) return;
        if(valueOld == 0 && valueNew == 1) {
            SetRevivalPerms();
            // reviving = true;
            StartCoroutine(ReturnToBodyCoroutine());
        }

    }

    private void SetVoiceRoom(bool isAfterlife) {
        if(!IsOwner) return;

        string roomName = isAfterlife ? AfterlifeVoiceRoom : LivingVoiceRoom;
        VoiceBroadcastTrigger broadcast = FindAnyObjectByType<VoiceBroadcastTrigger>();
        VoiceReceiptTrigger receipt = FindAnyObjectByType<VoiceReceiptTrigger>();

        if(broadcast == null || receipt == null) {
            // Player network objects can spawn before the scene's Dissonance setup.
            if(voiceRoomBindingRoutine == null)
                voiceRoomBindingRoutine = StartCoroutine(WaitForVoiceTriggers());
            return;
        }

        broadcast.RoomName = roomName;
        receipt.RoomName = roomName;
    }

    private IEnumerator WaitForVoiceTriggers() {
        while(IsSpawned && IsOwner &&
              (FindAnyObjectByType<VoiceBroadcastTrigger>() == null ||
               FindAnyObjectByType<VoiceReceiptTrigger>() == null)) {
            yield return null;
        }

        voiceRoomBindingRoutine = null;
        if(IsSpawned && IsOwner) SetVoiceRoom(afterlifePlayer.Value);
    }

    private IEnumerator ReturnToBodyCoroutine() {
        // The life update can arrive before the body spawn/reference on this client.
        NetworkObject body;
        while(!deadBodyReference.Value.TryGet(out body, NetworkManager)) {
            if(!IsSpawned) yield break;
            yield return null;
        }
        playerDeadBody = body.gameObject;
        Vector3 startPosition = transform.position;
        float elapsed = 0f;
        while(elapsed < returnDuration) {
            elapsed += Time.deltaTime;

            float t = elapsed / returnDuration;

            // Smooth the movement
            t = Mathf.SmoothStep(0f, 1f, t);

            transform.position = Vector3.Lerp(
                startPosition,
                playerDeadBody.transform.position,
                t
            );

            yield return null;
        }

        // Make absolutely sure we're exactly at the body
        transform.position = playerDeadBody.transform.position;

        // Restore player control here
        // Finish your transformation back into the player here
       
        RequestAfterLifeBoolChangeServerRpc(false);
        // UI manager will hear this and take 1.3 seconds to fade to black. We mimic that time and then return control.
        StartCoroutine(UndoAfterlifeEffects());
        
    }

    private IEnumerator UndoAfterlifeEffects() {
        yield return new WaitForSeconds(3f);
        SetPlayerPerms(true);
        GetComponent<PlayerHandler>().cameraReference.GetComponent<CameraEffectsManager>().NormalLayers();
        GetComponent<PlayerHandler>().cameraReference.GetComponent<CameraEffectsManager>().NormalEffects();
        UndoJumpscareEffects();
        DespawnDeadBodyServerRpc();
        playerDeadBody = null;
        if(storedClipA != null) AudioController.FadeToAnother(this, musicSourceA, .5f, storedClipA, storedVolumeA);
        else AudioController.FadeOutAudio(this, musicSourceA, .5f);
        if(storedClipB != null) AudioController.FadeToAnother(this, musicSourceB, .5f, storedClipB, storedVolumeB);
        else AudioController.FadeOutAudio(this, musicSourceB, .5f);
        if(IsServer) SetBodyMaterialsClientRpc(false); // do this false when..?
        else SetBodyMaterialsServerRpc(false);
    }
    #endregion


    // Both server-driven ghost attacks and owner-driven Angel/interaction damage
    // use the same authoritative life update and owner-only presentation.
    public void LoseLife(bool ghostAttack) {
        if(IsServer) ApplyDamage(ghostAttack, false);
        else if(IsOwner) RequestDamageServerRpc(ghostAttack, false);
    }

    public void LoseRemainingLives(bool ghostAttack) {
        if(IsServer) ApplyDamage(ghostAttack, true);
        else if(IsOwner) RequestDamageServerRpc(ghostAttack, true);
    }

    [ServerRpc]
    private void RequestDamageServerRpc(bool ghostAttack, bool allLives) {
        ApplyDamage(ghostAttack, allLives);
    }

    private void ApplyDamage(bool ghostAttack, bool allLives) {
        if(lives.Value <= 0 || afterlifePlayer.Value) return;
        AssignPurificationReference();
        bool enterAfterlife = purificationManagerScript.totalLives.Value >= 2;
        lives.Value = allLives ? 0 : lives.Value - 1;
        PlayDamageClientRpc(ghostAttack, lives.Value, enterAfterlife);
        if(lives.Value > 0) purificationManagerScript.UpdateCurrentLivesServerRpc();
    }

    [ClientRpc]
    private void PlayDamageClientRpc(bool ghostAttack, int remainingLives, bool enterAfterlife) {
        threeDimAudioSource.PlayOneShot(hitDamageClip);
        threeDimAudioSource.PlayOneShot(stingerClips[remainingLives]);
        if(!IsOwner) return;
        AssignPurificationReference();
        if(playerController.GetComponent<PlayerMovement>().isHiding) {
            foreach(HidingSpot spot in GameObject.FindObjectsByType<HidingSpot>(FindObjectsSortMode.None)) {
                if(spot.hidingHere.Value && spot.MatchesPlayer(OwnerClientId)) spot.Unhide();
            }
        }
        if(remainingLives != 0) return;

        GetComponent<Animator>().SetBool("Dead", true);
        playerArmsAnimator.ResetTrigger("DyingFromGhost");
        playerArmsAnimator.ResetTrigger("DyingFromAngel");
        playerArmsAnimator.SetTrigger(ghostAttack ? "DyingFromGhost" : "DyingFromAngel");
        SetPlayerPerms(false);
        Jumpscare(!ghostAttack);
        if(enterAfterlife) StartCoroutine(AfterlifeSequence());
    }

    private void AssignPurificationReference() {
        if(purificationManagerScript == null) {
            purificationManagerScript = GameObject.FindAnyObjectByType<PurificationManager>();
        }
    }

    [ServerRpc]
    private void RequestAfterLifeBoolChangeServerRpc(bool state) {
        if(state && lives.Value != 0) return;
        if(!state && lives.Value == 0) return;
        afterlifePlayer.Value = state;
    }

    [ServerRpc]
    private void SpawnDeadBodyServerRpc(Vector3 position, Quaternion rotation) {
        if(lives.Value != 0 || !afterlifePlayer.Value || playerDeadBody != null) return;
        playerDeadBody = Instantiate(playerDeadBodyPrefab, position, rotation);
        playerDeadBody.GetComponent<PlayerDeadBody>().playerID.Value = OwnerClientId;
        NetworkObject body = playerDeadBody.GetComponent<NetworkObject>();
        body.Spawn(true);
        deadBodyReference.Value = new NetworkObjectReference(body);
    }

    [ServerRpc]
    private void DespawnDeadBodyServerRpc() {
        if(lives.Value <= 0 || afterlifePlayer.Value) return;
        if(deadBodyReference.Value.TryGet(out NetworkObject body, NetworkManager)) body.Despawn();
        deadBodyReference.Value = new NetworkObjectReference((NetworkObject)null);
        playerDeadBody = null;
    }

    // Called by player reviving another. Will trigger OnLifeChanged in this script.
    [ServerRpc(RequireOwnership = false)]
    public void GainLifeServerRpc() {
        if(lives.Value != 0 || !afterlifePlayer.Value || playerDeadBody == null) return;
        AssignPurificationReference();

        lives.Value++;

        purificationManagerScript.UpdateCurrentLivesServerRpc();
    }

    private IEnumerator AfterlifeSequence() {
        cameraParent.transform.parent.GetComponent<Animator>().Play("DeathAnim");

        yield return new WaitForSeconds(1f);

        RequestAfterLifeBoolChangeServerRpc(true);

        yield return new WaitForSeconds(4f);

        if(IsServer) SetBodyMaterialsClientRpc(true); // do this false when..?
        else SetBodyMaterialsServerRpc(true);

        SetPlayerGhostPerms();

        yield return new WaitForSeconds(1f);
        cameraParent.transform.parent.GetComponent<Animator>().Play("AfterlifeAnim");
        UndoJumpscareEffects();
        GetComponent<PlayerHandler>().cameraReference.GetComponent<CameraEffectsManager>().AfterlifeLayers();
        // Spawn the player's ghost body now. Other players will see no change, because it will be spawned while
        // Simultaneously setting the real player's body (who would be starting to stand) as invisible.
        SpawnDeadBodyServerRpc(transform.position, transform.rotation);

        GetComponent<Animator>().SetBool("Dead", false);
        storedClipA = musicSourceA.clip;
        storedClipB = musicSourceB.clip;
        storedVolumeA = musicSourceA.volume;
        storedVolumeB = musicSourceB.volume;
        AudioController.FadeToAnother(this, musicSourceA, .5f, afterlifeAClip, 0.217f);//FadeInAudio(this, chaseClip, 3, .1f);
        AudioController.FadeToAnother(this, musicSourceB, .5f, afterlifeBClip, .85f);//FadeInAudio(this, chaseClip, 3, .1f);
        twoDimAudioSource.PlayOneShot(transitionClip);
    }

    public void Jumpscare(bool angel) {
        //saveSystem.SetMissionData(-1, GetComponent<CurseGameManager>().timeSpent, GetComponent<CurseGameManager>().livesLeft,
        //     GetComponent<CurseGameManager>().timeSpotted, GetComponent<CurseGameManager>().longestChase, GetComponent<CurseGameManager>().purifyState);

        if(!IsOwner) return;
        if(jumpscareRoutine != null) StopCoroutine(jumpscareRoutine);
        UndoJumpscareEffects();
        jumpscareRoutine = StartCoroutine(angel ? JumpscareAngelSequence() : JumpscareGhostSequence());
    }

    // This is a jumpscare that does not kill the player.
    // It occurs when the player is flashing the ghost too much with fulgor.
    public void JumpscareFulgor() {
        if(!IsOwner || lives.Value <= 0 || afterlifePlayer.Value) return;
        StartCoroutine(JumpscareFulgorSequence());
    }

    private IEnumerator JumpscareFulgorSequence() {
        fulgorJumpscare.SetActive(true);
        twoDimAudioSource.PlayOneShot(fulgorJumpscareClip, 1f);
        yield return new WaitForSeconds(.6f);
        fulgorJumpscare.GetComponent<Animator>().Play("Leave Jumpscare");
        fulgorJumpscare.SetActive(false);
    }

    // This needs to occur ONLY on client side, to the client that's being jumpscared.
    private IEnumerator JumpscareGhostSequence() {
        //masterMixer.SetFloat("MainVolumeParam", -80);
        #region Ghost Teleportation
        // Simply make the ghost go invisible and uninteractable for a bit..?
        /*
        realGhost.SetActive(false);
        realGhostChild.SetActive(false);
        handObjectParent.SetActive(false);
        realGhostChild.transform.parent = jumpscareObject.transform;
        realGhostChild.transform.position = jumpscareChildObject.transform.position;
        realGhostChild.transform.rotation = jumpscareChildObject.transform.rotation;
        realGhostChild.transform.localScale = new Vector3(1.7f, 1.7f, 1.7f);
        realGhostChild.GetComponent<Animator>().runtimeAnimatorController = jumpscareChildObject.GetComponent<Animator>().runtimeAnimatorController;
        realGhost.GetComponent<Enemy>().MakeVisible();
        realGhostChild.SetActive(true);
        */
        #endregion
        GetComponent<PlayerHandler>().cameraReference.GetComponent<CameraEffectsManager>().AfterlifeEffects(2f);
        twoDimAudioSource.PlayOneShot(jumpscareClip, 0.4f);
        ghostShadow.transform.GetChild(0).GetChild(0).GetComponent<ParticleSystem>().Stop();
        ghostShadow.transform.GetChild(0).GetChild(1).GetComponent<SkinnedMeshRenderer>().enabled = false;
        jumpscareObject.SetActive(true);
        fulgorJumpscare.SetActive(false);
        //foreach(GameObject ghostModel in jumpscareGhost) ghostModel.SetActive(true);
        jumpscareGhost[jumpscareGhostBodyIndex].SetActive(true);
        ghostShadow.SetActive(true); // animator on shadow not enabled.
        ghostShadow.transform.GetChild(0).GetComponent<Animator>().Play("Scream 0"); // done to only mimic the position.

        yield return new WaitForSeconds(1.13333f);
        //realGhostChild.GetComponent<Animator>().speed = 0;
        //jumpscareGhost.GetComponent<Animator>().speed = 0;
        ghostShadow.GetComponent<Animator>().enabled = true;
        ghostShadow.transform.GetChild(0).GetChild(0).GetComponent<ParticleSystem>().Play();
        ghostShadow.transform.GetChild(0).GetChild(1).GetComponent<SkinnedMeshRenderer>().enabled = true;
        jumpscareGhost[jumpscareGhostBodyIndex].SetActive(false);
        //if(GetComponent<PurificationManager>().cursedObjectScript != null) AudioController.FadeOutAudio(this, GetComponent<PurificationManager>().cursedObjectScript.pSourceB, .5f);
        //yield return new WaitForSeconds(1.5f);
        //  deathUI.SetActive(true);
        StartCoroutine(UpdateGrandLivesAndEndGame());

    }

    private IEnumerator JumpscareAngelSequence() {
        jumpscareLight.intensity = 5;
        GetComponent<PlayerHandler>().cameraReference.GetComponent<CameraEffectsManager>().JumpscareOnlyLayer();
        GetComponent<PlayerHandler>().cameraReference.GetComponent<CameraEffectsManager>().AfterlifeEffects(2f);

        jumpscareAngel.SetActive(true);
        jumpscareObject.SetActive(true);
        fulgorJumpscare.SetActive(false);
        twoDimAudioSource.PlayOneShot(jumpscareClip, 0.4f);

        //wait for 1 (?) seconds, then pause the game. Load a menu that's animated without using timescale. What to do about the pause menu functionality?
        yield return new WaitForSeconds(1.13333f);
        // realGhostChild.GetComponent<Animator>().speed = 0;

        //if(GetComponent<PurificationManager>().cursedObjectScript != null) AudioController.FadeOutAudio(this, GetComponent<PurificationManager>().cursedObjectScript.pSourceB, .5f);
        //yield return new WaitForSeconds(2.5f);
        // deathUI.SetActive(true);

        StartCoroutine(UpdateGrandLivesAndEndGame());
    }

    // If the purification manager finds that the new total Lives is 0, it will kick everyone.
    private IEnumerator UpdateGrandLivesAndEndGame() {
        yield return new WaitForSeconds(1f); // better way of doing this? What should we wait on?
        purificationManagerScript.UpdateCurrentLivesServerRpc();
    }

    private void UndoJumpscareEffects() {
        // turn off jumpscare parent, children.
        // stop particle system parent.
        ghostShadow.transform.GetChild(0).GetChild(0).GetComponent<ParticleSystem>().Stop();
        ghostShadow.transform.GetChild(0).GetChild(1).GetComponent<SkinnedMeshRenderer>().enabled = false;
        jumpscareObject.SetActive(false);
        jumpscareAngel.SetActive(false);
        fulgorJumpscare.SetActive(false);
        foreach(GameObject ghost in jumpscareGhost) ghost.SetActive(false);
        jumpscareLight.intensity = normalJumpscareLightIntensity;
        ghostShadow.SetActive(false);
        ghostShadow.GetComponent<Animator>().enabled = false;
        GetComponent<PlayerHandler>().cameraReference.GetComponent<CameraEffectsManager>().NormalLayers();

    }



    // SetPlayerPerms Activates or deactivates player permissions.
    public void SetPlayerPerms(bool state) {
        // Movement
        GetComponentInChildren<PlayerMovement>().playerAlive = state;

        // Camera Look
        CameraFollow cameraReference = GetComponent<PlayerHandler>().cameraReference;
        cameraReference.GetComponent<MouseLook>().playerAlive = state;
        cameraReference.GetComponent<InteractRaycast>().playerAlive = state;

        // Tool Usage
        if(!state) {
            lastStoredTool = GetComponent<ToolController>().heldIndex.Value;
            GetComponent<ToolController>().ForceToBarehand();
        }
        else {
            GetComponent<ToolController>().ForceToPrevhand(lastStoredTool);
        }
        GetComponent<ToolController>().playerAlive = state;

        // Pass Through walls
        if(state) {
            GetComponentInChildren<CapsuleCollider>().enabled = true;
        }
    }
    
    public void SetPlayerPermsIgnoreHands(bool state) {
        // Movement
        GetComponentInChildren<PlayerMovement>().playerAlive = state;
        // Camera Look
        CameraFollow cameraReference = GetComponent<PlayerHandler>().cameraReference;
        cameraReference.GetComponent<MouseLook>().playerAlive = state;
        cameraReference.GetComponent<InteractRaycast>().playerAlive = state;
        // Tool Usage
        GetComponent<ToolController>().playerAlive = state;
    }

    // SetPlayerGhostPerms Activates a specific restricted permission set, allowing the player to do some things.
    private void SetPlayerGhostPerms() {
        CameraFollow cameraReference = GetComponent<PlayerHandler>().cameraReference;
        cameraReference.GetComponent<MouseLook>().playerAlive = true; // 2
        GetComponent<ToolController>().playerAlive = false; // 3

        cameraReference.GetComponent<InteractRaycast>().playerAlive = true; // change this to true, and a ghostbool to true.
        cameraReference.GetComponent<InteractRaycast>().afterlife = true; // change this to true, and a ghostbool to true.

        // the interact raycast should do unique things if the ghostbool is true.
        // playerController.GetComponent<PlayerMovement>().enabled = true;
        GetComponentInChildren<PlayerMovement>().playerAlive = true;

    }

    private void SetRevivalPerms() {
        CameraFollow cameraReference = GetComponent<PlayerHandler>().cameraReference;

        cameraReference.GetComponent<InteractRaycast>().playerAlive = false; // change this to true, and a ghostbool to true.
        cameraReference.GetComponent<InteractRaycast>().afterlife = false; // change this to true, and a ghostbool to true.
        GetComponentInChildren<PlayerMovement>().playerAlive = false;
        GetComponentInChildren<CapsuleCollider>().enabled = false;
    }

    [ServerRpc(RequireOwnership = false)]
    private void SetBodyMaterialsServerRpc(bool ghost) {
        SetBodyMaterialsClientRpc(ghost);
    }

    // SetBodyMaterials changes the player's body and hands to be the normal color or a ghostly color.
    [ClientRpc(RequireOwnership = false)]
    private void SetBodyMaterialsClientRpc(bool ghost) {
        for(int i = 0; i < bodyMeshes.Length; i++) {
            
            bodyMeshes[i].material = ghost ? ghostBodyMat : normalBodyAMat;
            bodyMeshes[i].gameObject.layer = ghost ? LayerMask.NameToLayer("Afterlife") : 
                LayerMask.NameToLayer("Default");
        }
        bodyMeshes[0].material = ghost ? ghostBodyMat : normalBodyBMat;
        halo.material = ghost ? ghostBodyMat : haloNormalMat;
        halo.gameObject.layer = ghost ? LayerMask.NameToLayer("Afterlife") :
                LayerMask.NameToLayer("Default");
    }
}

