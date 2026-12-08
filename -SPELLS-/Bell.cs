using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

public class Bell : NetworkBehaviour {

    public AudioSource sourceTwoDim;
    public AudioClip[] evocareClips, airWhooshClips;

    private bool bellOnCooldown = false;
    private Coroutine cooldownRoutine;

    //public Animator bellAnimator;
    [SerializeField] private ParticleSystem soundParticles;
    [SerializeField] private float bellCooldownTime = 3.5f;

    private Enemy ghostScript;
    public bool ghostSearchWithSound = false;
    public int ghostSoundOdds = 3;
    public HashSet<Collider> collidersInside = new HashSet<Collider>();

    public override void OnNetworkSpawn() {
        gameObject.SetActive(false);
    }

    private void OnDisable() {
        if(cooldownRoutine != null) StopCoroutine(cooldownRoutine);
        cooldownRoutine = null;
        bellOnCooldown = false;
        collidersInside.Clear();

    }

    void Update() {
        if(!IsSpawned || !IsOwner) return;

        if(KeyBindingManager.GetKeyDown(GameAction.UseAbility)) {
            RingBellServerRpc();
        }
    }

    [ServerRpc]
    void RingBellServerRpc() {
        if(bellOnCooldown) return;
        bellOnCooldown = true;
        cooldownRoutine = StartCoroutine(BellCooldownTimer());

        // Local visual & audio effects
        RingBellClientRpc();
        GetComponentInParent<ToolController>().BellAnimation();

        // Ghost effects
        if(ghostScript == null) {
            ghostScript = GameObject.FindAnyObjectByType<Enemy>();
        }

        if(ghostScript != null) ghostSearchWithSound = ghostScript.GetComponent<GhostRandomizer>().searchWithSound;

        if(ghostScript != null && ghostSearchWithSound && !ghostScript.invisible.Value)
            ghostScript.walkPoint = gameObject.transform.parent.parent.parent.transform.GetChild(1).transform.position;

        collidersInside.RemoveWhere(col => col == null || !col.enabled || !col.gameObject.activeInHierarchy ||
            col.GetComponentInParent<EvocareClue>() == null || !col.GetComponentInParent<EvocareClue>().IsSpawned);
        foreach(Collider clue in collidersInside) {
            clue.GetComponentInParent<EvocareClue>().TriggerWhisper();
        }
    }

    [ClientRpc]
    void RingBellClientRpc() {
        // Local visual & audio effects
        //bellAnimator.Play("BellRing");
        soundParticles.Play();
        sourceTwoDim.PlayOneShot(evocareClips[Random.Range(0, evocareClips.Length)]);
        sourceTwoDim.PlayOneShot(airWhooshClips[Random.Range(0, airWhooshClips.Length)]);

        // Cursed Object effects
        TriggerCurse(true); // state here is not used. This may be wrong, depending on how ghost is synced.

    }

    private void OnTriggerEnter(Collider other) {
        TrackClue(other);
    }

    private void OnTriggerStay(Collider other) {
        TrackClue(other);
    }

    private void TrackClue(Collider other) {
        if(!IsSpawned || !IsServer || !isActiveAndEnabled)
            return;

        if(other.CompareTag("EvocareClue")) {
            EvocareClue clue = other.GetComponentInParent<EvocareClue>();
            if(clue != null && clue.IsSpawned)
                collidersInside.Add(other);
        }
    }

    private void OnTriggerExit(Collider other) {
        if(!IsSpawned || !IsServer)
            return;

        if(other.CompareTag("EvocareClue")) {
            RemoveAlgorClue(other);
        }
    }

    public void RemoveAlgorClue(Collider other) {
        collidersInside.Remove(other);
    }

    private IEnumerator BellCooldownTimer() {
        yield return new WaitForSeconds(bellCooldownTime);
        bellOnCooldown = false;
        cooldownRoutine = null;
    }

    public override void OnNetworkDespawn() {
        if(cooldownRoutine != null) StopCoroutine(cooldownRoutine);
        cooldownRoutine = null;
        bellOnCooldown = false;
        collidersInside.Clear();
    }

    private void TriggerCurse(bool state) {
        foreach(CursedObject objectee in gameObject.transform.parent.parent.parent.GetComponentInChildren<ToolController>().cursedObjectsWithinRange) {
            if(objectee != null) objectee.DisplayCurse(CursedObject.CurseType.EvocareTrait, state);
        }
    }
}

