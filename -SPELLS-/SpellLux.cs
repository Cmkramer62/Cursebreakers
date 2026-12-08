using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

public class SpellLux : NetworkBehaviour {

    public GameObject spawnedLightInstance;
    public GameObject lightPrefab;
    private bool previouslySpawnedVFX = false;
    public Transform magicFollowPoint;
    public GameObject stellaeSpell;

    public override void OnNetworkSpawn() {
        StartCoroutine(DelayedSpawning());
        // Lerp increase light
    }

    private IEnumerator DelayedSpawning() {
        // The player can spawn while the hub is still the active scene during a
        // match transition. Keep the effect with its player across scene loads.
        yield return null;
        if(!IsSpawned) yield break;

        if(!previouslySpawnedVFX) {
            previouslySpawnedVFX = true;

            spawnedLightInstance = GameObject.Instantiate(lightPrefab, NetworkObject.transform);
            stellaeSpell.GetComponent<SpellStellae>().spawnedLightInstance = spawnedLightInstance;
            spawnedLightInstance.GetComponent<DelayFollow>().target = magicFollowPoint;

            spawnedLightInstance.transform.GetChild(0).gameObject.SetActive(false);
            spawnedLightInstance.transform.GetChild(1).GetComponent<ParticleSystem>().Stop();
            spawnedLightInstance.transform.GetChild(2).GetComponent<ParticleSystem>().Play();
        }

        gameObject.SetActive(false);
    }


    private void OnEnable() {
        if(spawnedLightInstance != null) {
            spawnedLightInstance.transform.GetChild(0).gameObject.SetActive(true);
            spawnedLightInstance.transform.GetChild(1).GetComponent<ParticleSystem>().Play();
            //particles.GetComponent<DelayFollow>().enabled = true; always is true
        }
        // play expand anim on sphere?
    }

    private void OnDisable() {
        if(spawnedLightInstance != null && !stellaeSpell.activeSelf) {
            spawnedLightInstance.transform.GetChild(0).gameObject.SetActive(false);
            spawnedLightInstance.transform.GetChild(1).GetComponent<ParticleSystem>().Stop();
            spawnedLightInstance.transform.GetChild(2).GetComponent<ParticleSystem>().Play();
        }
        // play shrink anim on sphere?
    }

    public override void OnNetworkDespawn() {
        if(spawnedLightInstance != null) Destroy(spawnedLightInstance);
        spawnedLightInstance = null;
        previouslySpawnedVFX = false;
    }
}

