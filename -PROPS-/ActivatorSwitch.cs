using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ActivatorSwitch : MonoBehaviour {

    public GameObject[] objectsToAffect;

    //public bool inverse = false;

    public float intervalTime = 0f;
    public bool state = false;
    private Coroutine routine;

    public AudioSource source;
    public AudioClip clip;

    public void Activate() {
        if(routine != null) StopCoroutine(routine);
        routine = StartCoroutine(ActivationTimer());

        state = !state;
        if(GetComponent<Animator>()) GetComponent<Animator>().SetBool("State", state);
        if(source != null && clip != null) source.PlayOneShot(clip);
    }

    private IEnumerator ActivationTimer() {
        foreach(GameObject obj in objectsToAffect) {
            if(obj == null) {
                Debug.LogWarning("ActivatorSwitch has a missing target; skipping it.", this);
                continue;
            }
            if(obj.GetComponent<LightFlicker>()) {
                // It's a light, inverse its state.
                obj.GetComponent<LightFlicker>().InvertLightStateServerRpc();
            }
            else {
                // If it wasn't any of the types, it's a generic GameObject. Inverse its state.
                obj.SetActive(!obj.gameObject.activeSelf);
            }
            yield return new WaitForSeconds(intervalTime);
        }
        routine = null;
    }

}

