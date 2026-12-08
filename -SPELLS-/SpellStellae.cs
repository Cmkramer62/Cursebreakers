using System.Collections.Generic;
using System.Collections;
using UnityEngine;
using Unity.Netcode;
using UnityEngine.Animations;
using UnityEngine.SceneManagement;

public class SpellStellae : NetworkBehaviour {
    public NetworkVariable<bool> stellaeBeamShooting =
        new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public NetworkVariable<bool> stellaeCharging = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public GameObject flashlightUI, defaultLookPoint;

    public Light lightsource;

    public float sprintDuration, staminaRemaining, sprintRecoveryDec;
    public bool isTired, isFlashing = false;

    public InteractRaycast raycastScript;
    public ParticleSystem stellaeBeamParticles, stellaeAbsorbParticles;

    [SerializeField] private PlayerHandler playerHandlerScript;

    private ToolController toolController;
    private UIManager registeredUIManager;
    private Coroutine uiManagerRoutine;
    public GameObject spawnedLightInstance;
    public Transform magicFollowPoint, luxTransformPoint;
    public GameObject luxSpell, stellaeParticlesParent;
    public HashSet<Collider> collidersInside = new HashSet<Collider>();
    private readonly List<Collider> expiredClues = new List<Collider>();
    private Coroutine suckRoutine;
    [SerializeField] private List<Collider> collidersInsideDebug = new List<Collider>();

    // ============
    // Light Mode Variables
    // ============
    [SerializeField] private Color luxColor, stellaeColor;
    [SerializeField] private float luxLightIntensity, stellaeLightIntensity = 2.8f;
    [SerializeField] private float luxLightRange, stellaeLightRange = 11.6f;
    [SerializeField] private Material luxMaterial, stellaeMaterial;
    private Light lightReference;

    // ============
    // Audio Variables
    // ============
    [SerializeField] private AudioSource sourceMainEnergy, sourceCharging, sourceOneShots;
    [SerializeField] private AudioClip fullyChargedClip, noEnergyClip;

    public override void OnNetworkSpawn() {
        stellaeBeamShooting.OnValueChanged += OnFlashlightChanged;
        stellaeCharging.OnValueChanged += StellaeChargingEffects; 

        // Cache the controller used by the existing animation effects.
        if(playerHandlerScript != null) {
            toolController =
                playerHandlerScript.GetComponent<ToolController>();
        }

        // Apply the current state on every instance, including late joiners.
        ApplyFlashlightEffects(stellaeBeamShooting.Value);
        StellaeChargingEffects(false, stellaeCharging.Value);

        // Only the owning player needs to register with their UI manager.
        if(IsOwner) {
            SceneManager.sceneLoaded += OnSceneLoaded;
            BeginFindUIManager(SceneManager.GetActiveScene());
        }

        StartCoroutine(SetStellaeVFXPosition());
    }

    // SetStellaeVFXPosition() waits for LUX to spawn the light.
    // After, it assigns the lux transform as the constraint of the VFX.
    private IEnumerator SetStellaeVFXPosition() {
        var luxScript = luxSpell.GetComponent<SpellLux>();

        while(luxScript.spawnedLightInstance == null) {
            yield return null;
        }

        PositionConstraint constraint = stellaeParticlesParent.GetComponent<PositionConstraint>();
        // A reused player must not keep a constraint source from its previous
        // Lux light when a new network session starts.
        List<ConstraintSource> sources = new List<ConstraintSource>();
        ConstraintSource newSource = new ConstraintSource();
        newSource.sourceTransform = luxScript.spawnedLightInstance.transform;
        newSource.weight = 1.0f;
        sources.Add(newSource);
        constraint.SetSources(sources);
        constraint.enabled = true;
        constraint.constraintActive = true;

        gameObject.SetActive(false);

    }

    public override void OnNetworkDespawn() {
        ClearClues();
        stellaeBeamShooting.OnValueChanged -= OnFlashlightChanged;
        stellaeCharging.OnValueChanged -= StellaeChargingEffects;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if(uiManagerRoutine != null) {
            StopCoroutine(uiManagerRoutine);
            uiManagerRoutine = null;
        }
        UnregisterUIManager();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) {
        if(!IsOwner) return;
        BeginFindUIManager(scene);
    }

    private void BeginFindUIManager(Scene scene) {
        if(uiManagerRoutine != null) StopCoroutine(uiManagerRoutine);
        UnregisterUIManager();
        uiManagerRoutine = StartCoroutine(FindUIManager(scene));
    }

    // Wait for and register with the UI manager belonging to the loaded scene.
    private IEnumerator FindUIManager(Scene scene) {
        while(IsSpawned && scene.IsValid() && scene.isLoaded) {
            UIManager manager = UIManager.Instance;
            if(manager != null && manager.gameObject.scene == scene) {
                registeredUIManager = manager;
                manager.RegisterGeistlight(this);
                uiManagerRoutine = null;
                yield break;
            }
            yield return null;
        }
        uiManagerRoutine = null;
    }

    private void UnregisterUIManager() {
        if(registeredUIManager != null && registeredUIManager.geistlightScript == this) {
            registeredUIManager.geistlightScript = null;
        }
        registeredUIManager = null;
    }

    private void OnEnable() {
        SetLightToStellaeMode();
    }

    
    private void OnDisable() {
        SetLightToLuxMode();
        ClearClues();
        if(IsSpawned) {
            if(IsServer) {
                stellaeBeamShooting.Value = false;
                stellaeCharging.Value = false;
            }
            else if(IsOwner) {
                SetFlashlightServerRpc(false);
                ChangeChargingServerRpc(false);
            }
        }
        sourceCharging.Stop();
        sourceMainEnergy.Stop();
    }

    // Sets the light to have following presets of Lux. And targeting the left side.
    private void SetLightToLuxMode() {
        if(spawnedLightInstance != null) {
            spawnedLightInstance.GetComponent<DelayFollow>().target = luxTransformPoint;
            //spawnedLightInstance.GetComponent<DelayFollow>().SetNewValues(76.8f, 1200f, 22.5f, 20f);
            spawnedLightInstance.GetComponent<DelayFollow>().SetNewValues(76.8f, 300f, 15f, 99f, 500f);
            if(!luxSpell.activeSelf) {
                spawnedLightInstance.transform.GetChild(0).gameObject.SetActive(false);
                spawnedLightInstance.transform.GetChild(1).GetComponent<ParticleSystem>().Stop();
                spawnedLightInstance.transform.GetChild(2).GetComponent<ParticleSystem>().Play();
            }
            if(lightReference == null) lightReference = spawnedLightInstance.GetComponentInChildren<Light>();

            lightReference.range = luxLightRange;
            lightReference.color = luxColor;
            lightReference.intensity = luxLightIntensity;
            lightReference.GetComponent<MeshRenderer>().material = luxMaterial;
        }
    }

    // Set the light to have the following presets of Stellae. And targeting the right side.
    private void SetLightToStellaeMode() {
        // Set Follow point of the Lux Light to be target transform.
        // Change Lux light color.
        if(spawnedLightInstance != null) {
            spawnedLightInstance.GetComponent<DelayFollow>().target = magicFollowPoint;
            //spawnedLightInstance.GetComponent<DelayFollow>().SetNewValues(380f, 1200f, 7.2f, 100.8f);
            spawnedLightInstance.GetComponent<DelayFollow>().SetNewValues(600f, 600f, 25f, 150f, 1500f);

            spawnedLightInstance.transform.GetChild(0).gameObject.SetActive(true);
            spawnedLightInstance.transform.GetChild(1).GetComponent<ParticleSystem>().Play();

            if(lightReference == null) lightReference = spawnedLightInstance.GetComponentInChildren<Light>();

            lightReference.range = stellaeLightRange;
            lightReference.color = stellaeColor;
            lightReference.intensity = stellaeLightIntensity;
            lightReference.GetComponent<MeshRenderer>().material = stellaeMaterial;
        }
    }


    private void OnFlashlightChanged(bool oldValue, bool newValue) {
        ApplyFlashlightEffects(newValue);
    }

    // Handles local visual, audio, particle, and animation effects.
    // This method does NOT change the NetworkVariable.
    private void ApplyFlashlightEffects(bool enabled) {
        isFlashing = enabled;

        if(lightsource != null) {
            StartCoroutine(
                LightHelper.LerpLight(enabled, lightsource, 0.5f, 0.3f)
            );
        }

        if(enabled) {
            if(stellaeBeamParticles != null) {
                stellaeBeamParticles.Play();
            }

            if(toolController != null) {
                toolController.GeistlightAnimation(true);
            }

            if(sourceMainEnergy != null) {
                AudioController.FadeInAudio(this, sourceMainEnergy, 0.5f, 0.35f);
            }
        }
        else {
            if(stellaeBeamParticles != null) {
                stellaeBeamParticles.Stop();
            }

            if(toolController != null) {
                toolController.GeistlightAnimation(false);
            }

            if(sourceMainEnergy != null) {
                AudioController.FadeOutAudio(this, sourceMainEnergy, 0.5f);
            }
        }
    }

    private void StellaeChargingEffects(bool oldValue, bool newValue) {
        if(newValue) {
            stellaeAbsorbParticles.Play();

            if(sourceCharging != null) {
                AudioController.FadeInAudio(this, sourceCharging, 0.5f, 0.35f);
            }
        }
        else {
            stellaeAbsorbParticles.Stop();

            if(sourceCharging != null) {
                AudioController.FadeOutAudio(this, sourceCharging, 0.5f);
            }
        }
    }

    // Requests a state change from the server.
    [ServerRpc]
    private void SetFlashlightServerRpc(bool enabled) {
        stellaeBeamShooting.Value = enabled;
    }

    private void Update() {
        if(!IsSpawned) return;
        PruneClues();
        collidersInsideDebug.Clear();
        collidersInsideDebug.AddRange(collidersInside);

        // We don't start charging if entering a clue with full charge. But if the player expends, while inside, this catches that and charges.
        if(IsOwner && !stellaeCharging.Value && stellaeBeamShooting.Value && collidersInside.Count > 0 && staminaRemaining != sprintDuration)
            BeginAbsorbing();

        if(!IsOwner) {
            return;
        }

        // Activate while holding F, provided the player isn't tired.
        if(KeyBindingManager.GetKeyDown(GameAction.UseAbility) && !isTired && !stellaeBeamShooting.Value) {
            SetFlashlightServerRpc(true);
        }

        // Turn off when F is released or the player becomes tired.
        else if( (KeyBindingManager.GetKeyUp(GameAction.UseAbility) && stellaeBeamShooting.Value) || (isTired && stellaeBeamShooting.Value) ) {
            SetFlashlightServerRpc(false);
            if(isTired && stellaeBeamShooting.Value) {
                PlayOutOfEnergyServerRpc();
            }
        }
        else if(KeyBindingManager.GetKeyDown(GameAction.UseAbility) && isTired && !stellaeBeamShooting.Value) {
            PlayOutOfEnergyServerRpc();
        }
    }

    [ServerRpc]
    private void PlayOutOfEnergyServerRpc() {
        PlayOutOfEnergyClientRpc();
    }

    [ClientRpc]
    private void PlayOutOfEnergyClientRpc() {
        if(!sourceOneShots.isPlaying) sourceOneShots.PlayOneShot(noEnergyClip);
    }

    [ServerRpc]
    public void PlayFullEnergyServerRpc() {
        PlayFullEnergyClientRpc();
    }

    [ClientRpc]
    private void PlayFullEnergyClientRpc() {
        if(!sourceOneShots.isPlaying) sourceOneShots.PlayOneShot(fullyChargedClip);
    }

    private void OnTriggerEnter(Collider other) {
        TrackClue(other);
    }

    private void OnTriggerStay(Collider other) {
        TrackClue(other);
    }

    private void TrackClue(Collider other) {
        // The server reveals clues; the owner also tracks overlaps for local energy/UI.
        if(!IsSpawned || (!IsServer && !IsOwner) || !isActiveAndEnabled)
            return;

        if(other.CompareTag("StellaeClue")) {
            StellaeClue clue = other.GetComponent<StellaeClue>();
            if(clue == null || !clue.IsSpawned || !collidersInside.Add(other)) return;
            if(IsServer) clue.PlayerWithAlgorEntered();
            if(IsOwner && staminaRemaining != sprintDuration)
                BeginAbsorbing();
        }
    }

    public void RemoveAtCollider(Collider other) {
        if(!collidersInside.Remove(other)) return;
        if(IsServer && other != null) {
            StellaeClue clue = other.GetComponent<StellaeClue>();
            if(clue != null && clue.IsSpawned) clue.PlayerWithAlgorLeft();
        }

        if(collidersInside.Count == 0) {
            CancelAbsorbing();
            if(IsSpawned && IsServer)
                stellaeCharging.Value = false;
            if(IsSpawned && IsOwner)
                ChangeChargingServerRpc(false);
        }
    }

    private void BeginAbsorbing() {
        if(suckRoutine == null && !stellaeCharging.Value)
            suckRoutine = StartCoroutine(StellaeSuckRoutine());
    }

    private void CancelAbsorbing() {
        if(suckRoutine != null) StopCoroutine(suckRoutine);
        suckRoutine = null;
    }

    private void PruneClues() {
        expiredClues.Clear();
        foreach(Collider col in collidersInside) {
            if(col == null || !col.enabled || !col.gameObject.activeInHierarchy ||
                col.GetComponent<StellaeClue>() == null || !col.GetComponent<StellaeClue>().IsSpawned)
                expiredClues.Add(col);
        }
        foreach(Collider col in expiredClues) RemoveAtCollider(col);
    }

    private void ClearClues() {
        CancelAbsorbing();
        foreach(Collider col in collidersInside) {
            if(IsServer && col != null) {
                StellaeClue clue = col.GetComponent<StellaeClue>();
                if(clue != null && clue.IsSpawned) clue.PlayerWithAlgorLeft();
            }
        }
        collidersInside.Clear();
    }

    private IEnumerator StellaeSuckRoutine() {
        yield return new WaitForSeconds(2f);
        suckRoutine = null;
        PruneClues();
        if(IsSpawned && IsOwner && isActiveAndEnabled && collidersInside.Count > 0 && staminaRemaining < sprintDuration) {
            ChangeChargingServerRpc(true);
        }
    }

    private void OnTriggerExit(Collider other) {
        if(!IsSpawned || (!IsServer && !IsOwner))
            return;

        if(other.CompareTag("StellaeClue")) {
            RemoveAtCollider(other);
        }
    }

    [ServerRpc]
    public void ChangeChargingServerRpc(bool state) {
        stellaeCharging.Value = state && isActiveAndEnabled;
    }
}

