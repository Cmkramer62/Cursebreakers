using UnityEngine;
using Unity.Netcode;
using UnityEngine.Animations;
using System.Collections;

public class HolyWaterProjectile : MonoBehaviour {
    private bool hasHit;

    [SerializeReference] private float duration = 5f;

    // AUDIO
    [SerializeField] private AudioClip[] waterSplashClips;
    public AudioClip[] SplashClips => waterSplashClips;

    public void Awake() {
        StartCoroutine(DeathTimer());
        // This collision projectile only exists on the server. HolyWater's client
        // RPC plays its splash on every listener, including the host, exactly once.
    }

    private void OnTriggerEnter(Collider other) {
        if(hasHit || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
            return;

        Debug.Log("water touch: " + other.name);

        ProfanusClue blood = other.GetComponentInParent<ProfanusClue>();

        if(blood == null || !blood.IsSpawned)
            return;

        hasHit = true;

        blood.ApplyHolyWater();

        //GameObject.Destroy(gameObject);
    }

    private IEnumerator DeathTimer() {
        yield return new WaitForSeconds(duration);
        GameObject.Destroy(gameObject);
    }
}

