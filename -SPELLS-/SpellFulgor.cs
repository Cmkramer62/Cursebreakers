using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using UnityEngine.SceneManagement;
using UnityEngine.Animations;

public class SpellFulgor : NetworkBehaviour {

    public GameObject lightFlash;
    public AudioSource source;
    public AudioClip flashClip;
    public AudioClip[] airWhooshClips;

    private bool flashOnCooldown = false;
    public float staminaRemaining = 5f, sprintDuration = 5f;
    public Image sprintBar;
    public GameObject cameraUI;

    [SerializeField] private ParticleSystem auraFlashParticles;
    private GameObject fulgorShadow;
    private Coroutine personalFlashRoutine, visualFlashRoutine, cooldownRoutine;



    // Sanity Jumpscare
    public int minTimesToTriggerJumpscare = 3, maxTimesToTriggerJumpscare = 6;
    public int playerSawMeCount = 0;
    private float timer = 0f;
    [SerializeField] private LayerMask targetLayer;

    public override void OnNetworkSpawn() {
        StartCoroutine(SetShadow());
    }

    private IEnumerator SetShadow() {
        yield return WaitForNetworkSceneLoad();
        if(IsOwner) {
            FindShadow();
        }

        gameObject.SetActive(false);
    }

    public void OnEnable() {
        //cameraUI.SetActive(true);
       
    }

    private void OnDisable() {
        StopFlashEffects();
    }

    public override void OnNetworkDespawn() {
        StopFlashEffects();
    }

    private void StopFlashEffects() {
        if(personalFlashRoutine != null) StopCoroutine(personalFlashRoutine);
        if(visualFlashRoutine != null) StopCoroutine(visualFlashRoutine);
        if(cooldownRoutine != null) StopCoroutine(cooldownRoutine);
        personalFlashRoutine = visualFlashRoutine = cooldownRoutine = null;
        lightFlash.SetActive(false);
        //cameraUI.SetActive(false);
        flashOnCooldown = false;
        if(IsOwner && fulgorShadow != null) {
            fulgorShadow.GetComponent<FulgorShadow>().SetState(false);
            fulgorShadow.GetComponent<FulgorShadow>().SetShadowLookAt(true);
        }
    }

    private void FindShadow() {
        if(fulgorShadow != null) return;
        FulgorShadow shadow = FindAnyObjectByType<FulgorShadow>(FindObjectsInactive.Include);
        if(shadow == null) return;
        fulgorShadow = shadow.gameObject;
        LookAtConstraint constraint = shadow.GetComponent<LookAtConstraint>();
        constraint.SetSources(new List<ConstraintSource> {
            new ConstraintSource { sourceTransform = transform, weight = 1f }
        });
        constraint.enabled = true;
        constraint.constraintActive = true;
        shadow.SetState(false);
    }

    // Update is called once per frame
    void Update() {
        if(!IsSpawned || !IsOwner) return;

        if(KeyBindingManager.GetKeyDown(GameAction.UseAbility) && !flashOnCooldown) {
            TakePictureServerRpc();
            
            cooldownRoutine = StartCoroutine(Cooldown());
        }

        timer += Time.deltaTime;

        if(timer >= 15f) {
            timer = 0f;
            if(playerSawMeCount > 0) {
                playerSawMeCount--;
            }
        }
    }

    [ServerRpc]
    void TakePictureServerRpc() {
        TakePictureClientRpc();
        GetComponentInParent<ToolController>().CameraAnimation();
    }

    [ClientRpc]
    void TakePictureClientRpc() {
        if(!isActiveAndEnabled) return;
        if(IsOwner) {
            FindShadow();
            if(fulgorShadow != null && fulgorShadow.activeInHierarchy && fulgorShadow.GetComponent<FulgorShadow>().keepOn) {
                if(personalFlashRoutine != null) StopCoroutine(personalFlashRoutine);
                personalFlashRoutine = StartCoroutine(FlashPersonalEffects());
            }
        }
        if(visualFlashRoutine != null) StopCoroutine(visualFlashRoutine);
        visualFlashRoutine = StartCoroutine(FlashVisualEffects());
        auraFlashParticles.Play();
        source.PlayOneShot(airWhooshClips[Random.Range(0, airWhooshClips.Length)]);
    }

    private IEnumerator FlashVisualEffects() {
        source.PlayOneShot(flashClip, Random.Range(0.85f, 1f));
        staminaRemaining = 0;

        lightFlash.SetActive(true);
        TriggerCurse(true);
        yield return new WaitForSeconds(.05f);

        lightFlash.SetActive(false);
        yield return new WaitForSeconds(.05f);

        lightFlash.SetActive(true);
        yield return new WaitForSeconds(.05f);

        lightFlash.SetActive(false);
    }

    // Fulgor shadow should be on a light layer that is only shone by the fulgor light.
    // This layer everyone can see. In which case, this is not needed, and ppl other than
    // Caster can see the fulgor shadow. But for now, only the caster can see.
    private IEnumerator FlashPersonalEffects() {
        FulgorShadow shadow = fulgorShadow.GetComponent<FulgorShadow>();
        shadow.SetShadowLookAt(true);
        shadow.ShadowTrigger();
        // The raycast must test the newly moved shadow, not its previous flash position.
        Physics.SyncTransforms();
        // Check if the player saw me.
        Vector3 origin = transform.position;
        Vector3 direction = (fulgorShadow.transform.position - origin).normalized;
        float angle = Vector3.Angle(transform.forward, direction);

        if(angle <= 35f) {
            if(Physics.Raycast(origin, direction, out RaycastHit hit, 100f, targetLayer)) {
                // Hit something on targetLayer
                if(!fulgorShadow.GetComponent<FulgorShadow>().onCooldown && hit.collider.CompareTag("FulgorShadow")) {
                    playerSawMeCount++;

                    if(playerSawMeCount >= Random.Range(minTimesToTriggerJumpscare, maxTimesToTriggerJumpscare)) {
                        playerSawMeCount = 0;
                        // fulgor shadow is not seen this time, out in the world.
                        fulgorShadow.GetComponent<FulgorShadow>().StartCooldown();
                        GetComponentInParent<Death>().JumpscareFulgor();
                    }
                }

            }

        }


        fulgorShadow.GetComponent<FulgorShadow>().SetState(true);
        yield return null;
        fulgorShadow.GetComponent<FulgorShadow>().SetShadowLookAt(false);

        yield return new WaitForSeconds(.05f);

        fulgorShadow.GetComponent<FulgorShadow>().SetState(false);

        yield return new WaitForSeconds(.05f);

        fulgorShadow.GetComponent<FulgorShadow>().SetState(true);

        yield return new WaitForSeconds(.05f);

        fulgorShadow.GetComponent<FulgorShadow>().SetShadowLookAt(true);
        fulgorShadow.GetComponent<FulgorShadow>().SetState(false);
    }

    private void TriggerCurse(bool state) {
        foreach(CursedObject objectee in gameObject.transform.parent.parent.parent.GetComponent<ToolController>().cursedObjectsWithinRange) {
            if(objectee != null) objectee.DisplayCurse(CursedObject.CurseType.FulgorTrait, state);
        }
    }

    private IEnumerator Cooldown() {
        flashOnCooldown = true;
        yield return new WaitForSeconds(sprintDuration);
        flashOnCooldown = false;
        cooldownRoutine = null;
    }

    public void CameraUIUpdate() {
        staminaRemaining = Mathf.Clamp(staminaRemaining += 1f * Time.deltaTime, 0, sprintDuration);
        float sprintRemainingPercent = staminaRemaining / sprintDuration;
        //sprintBar.rectTransform.sizeDelta = new Vector2(sprintRemainingPercent * 175, sprintBar.rectTransform.sizeDelta.y);
    }

    private IEnumerator WaitForNetworkSceneLoad() {
        MultiplayerManager manager = MultiplayerManager.Instance;
        bool loadingMatchFromHub = manager != null && manager.IsMatchTransitioning &&
            SceneManager.GetActiveScene().name == manager.hubSceneName;
        if(SceneManager.GetActiveScene().isLoaded && !loadingMatchFromHub)
            yield break;

        bool sceneLoaded = false;

        void OnSceneEvent(SceneEvent sceneEvent) {
            if(sceneEvent.SceneEventType == SceneEventType.LoadEventCompleted) {
                sceneLoaded = true;
            }
        }

        NetworkManager.Singleton.SceneManager.OnSceneEvent += OnSceneEvent;

        while(!sceneLoaded) {
            yield return null;
        }

        NetworkManager.Singleton.SceneManager.OnSceneEvent -= OnSceneEvent;
    }
}

