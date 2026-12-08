using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using UnityEngine.Animations;
public class Radiatio : NetworkBehaviour  {

    public bool allowedToScan = true;
    public AudioSource source;
    public AudioClip beep; // play same beep but at different pitches.??

    [SerializeField] private ToolController toolController;
    [SerializeField] private GameObject scannerVFX, scannerCanvas;
    [SerializeField] private Transform magicFollowPoint, canvasFollowPoint, headTransformLookAt;

    public bool spawnedObj = false;
    // There will be 4 glyphs in total. 4th signifying strongest EMF.
    public List<GameObject> magicCanvasGlyphs = new List<GameObject>();
    public GameObject magicCanvasExlamationPointGlyph;
    public GameObject particles, canvas;
    [SerializeField] private GameObject chainsGlowing, chainsNormal;
    private readonly Dictionary<Collider, RadiatioClue> cluesInside = new Dictionary<Collider, RadiatioClue>();
    private readonly List<Collider> expiredColliders = new List<Collider>();

    // The server detects overlaps; ToolController replicates the smoothed display level.

    public override void OnNetworkSpawn() {
        toolController.amountOfRadiatioDetected.OnValueChanged += OnRadiatingCursesAmountChanged;
        toolController.visibleEMFLevel.OnValueChanged += OnScannerChanged;

        OnRadiatingCursesAmountChanged(0, toolController.amountOfRadiatioDetected.Value);
        OnScannerChanged(0, toolController.visibleEMFLevel.Value);

        StartCoroutine(DelayedSpawning());
    }

    private IEnumerator DelayedSpawning() {
        yield return null;
        if(!IsSpawned) yield break;

        if(!spawnedObj) {
            spawnedObj = true;

            // The player may be spawned in the hub before the network scene
            // switch. Parent both effects to the player so their targets and
            // lifetime remain together across that switch.
            particles = GameObject.Instantiate(scannerVFX, NetworkObject.transform);
            canvas = GameObject.Instantiate(scannerCanvas, NetworkObject.transform);

            //Debug.Log($"Created particles: {particles.name}, ID: {particles.GetInstanceID()}");
            //Debug.Log($"Created canvas: {canvas.name}, ID: {canvas.GetInstanceID()}");
            /*
            magicCanvasGlyphs = new GameObject[4] {canvas.transform.GetChild(0).GetChild(0).gameObject,
                canvas.transform.GetChild(0).GetChild(1).gameObject,
                    canvas.transform.GetChild(0).GetChild(2).gameObject,
                        canvas.transform.GetChild(0).GetChild(3).gameObject};
            */

            for(int i = 0; i < 8; i++) {
                magicCanvasGlyphs.Add(canvas.transform.GetChild(0).GetChild(i).gameObject);
            } 

            magicCanvasExlamationPointGlyph = canvas.transform.GetChild(0).GetChild(8).gameObject;
            particles.GetComponent<DelayFollow>().target = magicFollowPoint;
            canvas.GetComponent<DelayFollow>().target = canvasFollowPoint;

            // Setting EMF Magic Canvas's LookAtConstraint to be towards our headTransform. (Of the individual spawned player)
            LookAtConstraint constraint = canvas.GetComponent<LookAtConstraint>();
            List<ConstraintSource> sources = new List<ConstraintSource>();
            constraint.GetSources(sources);
            ConstraintSource newSource = new ConstraintSource();
            newSource.sourceTransform = headTransformLookAt;
            newSource.weight = 1.0f;
            sources.Add(newSource);
            constraint.SetSources(sources);
            constraint.enabled = true;
            constraint.constraintActive = true;

            LookAtConstraint constraint2 = particles.GetComponent<LookAtConstraint>();
            List<ConstraintSource> sources2 = new List<ConstraintSource>();
            constraint2.GetSources(sources2);
            ConstraintSource newSource2 = new ConstraintSource();
            newSource2.sourceTransform = headTransformLookAt;
            newSource2.weight = 1.0f;
            sources2.Add(newSource2);
            constraint2.SetSources(sources2);
            constraint2.enabled = true;
            constraint2.constraintActive = true;

            // this will not work. you need to have them on a layer that's invisble to the camera, and then put back on.
            //particles.SetActive(false);
            //canvas.SetActive(false);

            particles.GetComponentInChildren<ParticleSystem>().Stop();
            canvas.SetActive(false);
            // turn off particles, then wait 1 sec, then set layer.
            // similarily, the glyphs should have in and out anims. Nothing crazy.
        }

        gameObject.SetActive(false);
    }

    private void OnEnable() {
        if(particles != null) {
            particles.transform.GetChild(0).GetComponent<ParticleSystem>().Play();
            particles.transform.GetChild(1).GetComponent<ParticleSystem>().Play();
            canvas.SetActive(true);
            //play sound effect too?
            //start/resume playING passive thrumming sound.
            chainsGlowing.SetActive(true);
            chainsNormal.SetActive(false);

            OnScannerChanged(0, toolController.visibleEMFLevel.Value);
            OnRadiatingCursesAmountChanged(0, toolController.amountOfRadiatioDetected.Value);
            particles.GetComponent<DelayFollow>().enabled = true;
            canvas.GetComponent<DelayFollow>().enabled = true;
        }
        // play expand anim
    }

    private void OnDisable() {
        if(particles != null) {
            particles.transform.GetChild(0).GetComponent<ParticleSystem>().Stop();
            particles.transform.GetChild(1).GetComponent<ParticleSystem>().Stop();
            canvas.SetActive(false);
            chainsGlowing.SetActive(false);
            chainsNormal.SetActive(true);
            //play sound effect too?
            //Pause playING passive thrumming sound.
            particles.GetComponent<DelayFollow>().enabled = false;
            canvas.GetComponent<DelayFollow>().enabled = false;
        }
        cluesInside.Clear();
        if(IsSpawned && IsServer && toolController != null && toolController.IsSpawned)
            toolController.realEMFLevel.Value = 0;
        // play shrink anim on uI
    }


    void OnScannerChanged(int oldValue, int newValue) {
        //Debug.Log("Scanner owner: " + IsOwner);
         ScannerEffects(newValue);
        //scannerValue.Value = newValue;
    }

   // 8=4,7=4, 6=3,5=3, 4=2,3=2, 2=1,1=1, 0=0
    void ScannerEffects(int newValue) {
        if(gameObject.activeInHierarchy) {
            //Debug.Log("Scanner new: " + newValue);
            //int newAmount = (newValue / 2) + (newValue % 2);

            for(int i = 0; i < magicCanvasGlyphs.Count; i++) {
                magicCanvasGlyphs[i].SetActive(i < newValue);
            }
            if(newValue != 0) {
                source.pitch = .8f;
                source.pitch += newValue / 10f;
                source.PlayOneShot(beep);
            }
        }
    }

    private void OnRadiatingCursesAmountChanged(int oldValue, int newValue) {
        RadiatingCursesEffects(newValue);
    }

    private void RadiatingCursesEffects(int newValue) {
        if(gameObject.activeInHierarchy && magicCanvasExlamationPointGlyph != null) {
            if(newValue > 0) {
                magicCanvasExlamationPointGlyph.SetActive(true);
            }

            else {
                magicCanvasExlamationPointGlyph.SetActive(false);
            }
        }
    }

    public override void OnNetworkDespawn() {
        toolController.amountOfRadiatioDetected.OnValueChanged -= OnRadiatingCursesAmountChanged;
        toolController.visibleEMFLevel.OnValueChanged -= OnScannerChanged;
        cluesInside.Clear();
        if(particles != null) Destroy(particles);
        if(canvas != null) Destroy(canvas);
        particles = null;
        canvas = null;
        spawnedObj = false;
        magicCanvasGlyphs.Clear();
        magicCanvasExlamationPointGlyph = null;
    }

    private void OnTriggerEnter(Collider other) {
        TrackClue(other);
    }

    private void OnTriggerStay(Collider other) {
        // Also recover overlaps when the spell is equipped inside an existing clue.
        TrackClue(other);
    }

    private void TrackClue(Collider other) {
        // ToolController's readings are server-written, including for remote players.
        if(!IsSpawned || !IsServer || !isActiveAndEnabled || !other.CompareTag("EMFClue"))
            return;

        RadiatioClue clue = other.GetComponentInParent<RadiatioClue>();
        if(clue != null && clue.IsSpawned) {
            cluesInside[other] = clue;
            RefreshReading();
        }
    }

    private void OnTriggerExit(Collider other) {
        if(IsSpawned && IsServer && cluesInside.Remove(other))
            RefreshReading();
    }

    private void FixedUpdate() {
        if(IsSpawned && IsServer && cluesInside.Count > 0)
            RefreshReading();
    }

    private void RefreshReading() {
        int strongestLevel = 0;
        expiredColliders.Clear();
        foreach(var entry in cluesInside) {
            if(entry.Key == null || !entry.Key.enabled || !entry.Key.gameObject.activeInHierarchy ||
                entry.Value == null || !entry.Value.IsSpawned) {
                expiredColliders.Add(entry.Key);
                continue;
            }
            strongestLevel = Mathf.Max(strongestLevel, entry.Value.emfLevel.Value);
        }
        foreach(Collider expired in expiredColliders)
            cluesInside.Remove(expired);

        toolController.realEMFLevel.Value = strongestLevel;
    }

}

