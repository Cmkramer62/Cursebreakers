using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

public class Thermometer : NetworkBehaviour {

    //public GameObject[] levelsUI;
    public bool allowedToScan = true;
    public AudioSource source;
    //public AudioClip beep; // play same beep but at different pitches.??

    private Coroutine fluctuationRoutine;
    [SerializeField] private ToolController toolController;
    [SerializeField] private Renderer rend;
    [SerializeField] private Light crystalLight;
    [SerializeField] private ParticleSystem iceParticles;

    [SerializeField] private Color roomTempColor, freezingColor;//= 6F0F00, 20006F ;
    private Material tempMaterial;
    public HashSet<Collider> collidersInside = new HashSet<Collider>();
    private readonly List<Collider> expiredClues = new List<Collider>();

    public override void OnNetworkSpawn() {
        toolController.defaultTemp.OnValueChanged += OnScannerChanged;
        tempMaterial = new Material(rend.sharedMaterial);
        rend.material = tempMaterial;
        ThermometerEffects(toolController.defaultTemp.Value);
        gameObject.SetActive(false);
    }

    private void OnEnable() {
        allowedToScan = true;
        if(tempMaterial != null)
            ThermometerEffects(toolController.defaultTemp.Value);
    }

    void OnScannerChanged(int oldValue, int newValue) {
        ThermometerEffects(newValue);
    }

    public void ThermometerEffects(int level) {
        if(tempMaterial == null) return;

        // Audio Section
        //source.pitch = .8f;
        //source.pitch += level / 30f;
        //if(gameObject.activeSelf) source.PlayOneShot(beep);

        // -20 = blue, 60 = red
        // -20 = blue, 60 = red
        // -20 = blue, 60 = red
        float t = Mathf.InverseLerp(-20f, 60f, level);

        Color temperatureColor = Color.Lerp(
            freezingColor,
            roomTempColor,
            t
        );

        // Light
        crystalLight.color = temperatureColor;

        // Crystal material emission
        float intensity = 1f;
        Color emissiveColor = temperatureColor * intensity;
        tempMaterial.SetColor("_EmissionColor", emissiveColor);

        // SFX
        float targetVolume = Mathf.InverseLerp(0f, -20f, level) * 0.65f;
        if(targetVolume != 0) {
            source.volume = targetVolume;
        }
        else {
            source.volume = 0;
        }

        // Particles
        if(level <= -15) {
            iceParticles.Play();
        }
        else {
            iceParticles.Stop();
        }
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

        if(other.CompareTag("AlgorClue")) {
            AlgorClue clue = other.GetComponent<AlgorClue>();
            if(clue != null && clue.IsSpawned && collidersInside.Add(other))
                clue.PlayerWithAlgorEntered();
        }
    }

    private void OnTriggerExit(Collider other) {
        if(!IsSpawned || !IsServer)
            return; 
        
        if(other.CompareTag("AlgorClue")) {
            RemoveAlgorClue(other);
        }
    }

    public void RemoveAlgorClue(Collider other) {
        if(!collidersInside.Remove(other) || other == null) return;
        AlgorClue clue = other.GetComponent<AlgorClue>();
        if(IsServer && clue != null && clue.IsSpawned)
            clue.PlayerWithAlgorLeft();
    }

    public void PruneClues() {
        expiredClues.Clear();
        foreach(Collider col in collidersInside) {
            if(col == null || !col.enabled || !col.gameObject.activeInHierarchy ||
                col.GetComponent<AlgorClue>() == null || !col.GetComponent<AlgorClue>().IsSpawned)
                expiredClues.Add(col);
        }
        foreach(Collider col in expiredClues)
            RemoveAlgorClue(col);
    }

    private void OnDisable() {
        ClearClues();
    }

    private void ClearClues() {
        foreach(var thing in collidersInside) {
            if(IsServer && thing != null) {
                AlgorClue clue = thing.GetComponent<AlgorClue>();
                if(clue != null && clue.IsSpawned)
                    clue.PlayerWithAlgorLeft();
            }
        }
        collidersInside.Clear();
    }

    public override void OnNetworkDespawn() {
        ClearClues();
        toolController.defaultTemp.OnValueChanged -= OnScannerChanged;
        if(tempMaterial != null)
            Destroy(tempMaterial);
    }

    public int AmountOfHiddenIceCrystalsNearby() {
        return collidersInside.Count;
    }
}

