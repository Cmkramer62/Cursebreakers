using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

public class HolyWater : NetworkBehaviour {


    public NetworkVariable<bool> active = new NetworkVariable<bool>(false);
    public ParticleSystem steamParticle, sprayParticle;
    public Animator chaliceAnimator;
    [SerializeField] private GameObject holyWaterProjectilePrefab;
    [SerializeField] private Transform waterSpawnPoint;

    [SerializeField] private float throwForce = 8f;
    [SerializeField] private float upwardForce = 2f;

    // AUDIO
    [SerializeField] private AudioSource source;
    [SerializeField] private AudioClip[] waterSplashClips;

    public void OnEnable() {
        if(IsSpawned && IsServer) GetComponentInParent<ToolController>().CheckHolyWater();
        TurnSteam(active.Value);
        /*
                if(active.Value) {
                    steamParticle.Pause();
                    steamParticle.gameObject.SetActive(false);
                    steamParticle.gameObject.SetActive(true);
                    steamParticle.

                }
        */
    }

    public override void OnNetworkSpawn() {
        // Subscribe to changes
        active.OnValueChanged += OnHolyChanged;

        gameObject.SetActive(false);
    }

    public override void OnNetworkDespawn() {
        active.OnValueChanged -= OnHolyChanged;
        TurnSteam(false);
    }

    private void OnDisable() {
        TurnSteam(false);
    }

    public void OnHolyChanged(bool oldValue, bool newValue) {
        TurnSteam(newValue);
    }

    public void TurnSteam(bool state) {
        if(state && isActiveAndEnabled) steamParticle.Play();
        else steamParticle.Stop();
    }


    private void Update() {
        if(!IsSpawned || !IsOwner) {
            return;
        }

        // Activate while holding F, provided the player isn't tired.
        if(KeyBindingManager.GetKeyDown(GameAction.UseAbility)) {
            // Splash Water
            ThrowHolyWaterServerRpc();
        }
    }

    [ServerRpc]
    private void ThrowHolyWaterServerRpc() {
        // Select once so every listener hears the same splash variation and pitch.
        AudioClip[] clips = GetSplashClips();
        int clipIndex = clips != null && clips.Length > 0 ? Random.Range(0, clips.Length) : -1;
        ThrowHolyWaterClientRpc(clipIndex, Random.Range(.9f, 1.1f));

        // Physics detection.
        ThrowHolyWater();
        // How to detect if it touches a blood spot?
    }

    [ClientRpc]
    private void ThrowHolyWaterClientRpc(int clipIndex, float pitch) {
        // animation of chalice.
        // sound effects.
        // spawn water particles. They have collision enabled.
        sprayParticle.Play();
        chaliceAnimator.Play("Holy Water Throw Anim");
        AudioClip[] clips = GetSplashClips();
        if(source != null && clips != null && clipIndex >= 0 && clipIndex < clips.Length && clips[clipIndex] != null) {
            source.pitch = pitch;
            source.PlayOneShot(clips[clipIndex]);
        }
    }

    private AudioClip[] GetSplashClips() {
        // Preserve the splash sounds already authored on the projectile prefab.
        HolyWaterProjectile projectile = holyWaterProjectilePrefab != null
            ? holyWaterProjectilePrefab.GetComponent<HolyWaterProjectile>() : null;
        if(projectile != null && projectile.SplashClips != null && projectile.SplashClips.Length > 0)
            return projectile.SplashClips;
        return waterSplashClips;
    }

    private void ThrowHolyWater() {
        if(!IsServer)
            return;

        GameObject projectile = Instantiate(
            holyWaterProjectilePrefab,
            waterSpawnPoint.position,
            waterSpawnPoint.rotation
        );

        Rigidbody rb = projectile.GetComponent<Rigidbody>();

        Vector3 launchDirection =
            waterSpawnPoint.forward + Vector3.up * (upwardForce / throwForce);

        launchDirection.Normalize();

        rb.AddForce(launchDirection * throwForce, ForceMode.Impulse);
    }
}

