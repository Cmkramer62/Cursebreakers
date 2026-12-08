using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using UnityEngine.Rendering.Universal;

public class ProfanusClue : NetworkBehaviour {
    public NetworkVariable<bool> profaneBlood = new NetworkVariable<bool>(false);

    [HideInInspector] public ProfanusClueEmitter emitterScript;
    [HideInInspector] public int duration;

    [SerializeField] private NetworkVariable<int> playersWithAlgorPresent = new NetworkVariable<int>(0);
    [SerializeField] private bool kill = false;

    // SOUND Section
    [SerializeField] private AudioSource source;
    [SerializeField] private AudioClip hissingClip;

    // VFX
    [SerializeField] private ParticleSystem steamParticles;

    public bool played = false;
    private Coroutine audioLerpingRoutine;

    // Start is called before the first frame update
    public override void OnNetworkSpawn() {
        if(IsServer) {
            StartCoroutine(LifecycleTimer());
        }
    }

    // Simply starts a timer of duration x, and then destroys itself after that duration.
    private IEnumerator LifecycleTimer() {
        yield return new WaitForSeconds(duration);
        if(IsSpawned) NetworkObject.Despawn();
    }

    public override void OnNetworkDespawn() {
        StopAllCoroutines();
        if(IsServer && emitterScript != null)
            emitterScript.RemoveClue(gameObject);
    }

    public void PlayerWithAlgorEntered() {
        if(!IsSpawned || !IsServer) return;
        playersWithAlgorPresent.Value++;
    }

    public void PlayerWithAlgorLeft() {
        if(!IsSpawned || !IsServer) return;
        playersWithAlgorPresent.Value = Mathf.Max(0, playersWithAlgorPresent.Value - 1);
    }

    public void ApplyHolyWater() {
        // Projectiles run on the server. Only confirmed profane blood reacts.
        if(!IsSpawned || !IsServer || !profaneBlood.Value) return;
        ApplyHolyEffectsClientRpc();
    }

    [ClientRpc]
    private void ApplyHolyEffectsClientRpc() {
        steamParticles.Play();
        source.pitch = Random.Range(.9f, 1.1f);
        source.PlayOneShot(hissingClip);
    }
}
