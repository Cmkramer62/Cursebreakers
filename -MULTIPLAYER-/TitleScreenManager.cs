using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Animations;
using System.Collections;

public class TitleScreenManager : MonoBehaviour {

    [SerializeField] private GameObject titleScreen, mainSelection;
    [SerializeField] private float timeBeforeAnyKeyStart = 3f, anyKeyStartAnimationTime = 1f;

    private bool allowedToAnyKeyPress = false, anyKeyPressed = false;

    public AudioSource source;
    public AudioClip anyKeyStartClip, buttonClip;

    private void Start() {
        StartCoroutine(AnyKeyStartDelayRoutine());
    }

    private void Update() {
        if(!allowedToAnyKeyPress || anyKeyPressed || !Input.anyKeyDown) return;

        anyKeyPressed = true;
        StartGame();
    }

    public void StartGame() {
        StartCoroutine(AnyKeyStartRoutine());
    }

    private IEnumerator AnyKeyStartDelayRoutine() {
        yield return new WaitForSeconds(3f);
        allowedToAnyKeyPress = true;
    }

    private IEnumerator AnyKeyStartRoutine() {
        titleScreen.SetActive(false);
        source.PlayOneShot(anyKeyStartClip);
        source.PlayOneShot(buttonClip);
        yield return new WaitForSeconds(anyKeyStartAnimationTime);

        mainSelection.SetActive(true);
    }
}
