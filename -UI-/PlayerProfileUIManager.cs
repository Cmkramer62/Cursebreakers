using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class PlayerProfileUIManager : MonoBehaviour {
    [SerializeField] private TMP_Text playerLevelText;
    [SerializeField] private Slider levelProgressSlider;
    [SerializeField] private TMP_Text xpIntoLevelText;
    [SerializeField] private TMP_Text xpToNextLevelText;
    [SerializeField] private TMP_Text graceText;
    [SerializeField] private TMP_Text maliceText;

    private PlayerProfileManager profile;

    private void OnEnable() {
        if (levelProgressSlider != null) {
            levelProgressSlider.interactable = false;
            levelProgressSlider.minValue = 0;
            levelProgressSlider.maxValue = PlayerProfileManager.XpPerLevel;
        }
        StartCoroutine(BindProfile());
    }

    private IEnumerator BindProfile() {
        if (MultiplayerManager.Instance == null) {
            RefreshLabels();
            yield return new WaitUntil(() => MultiplayerManager.Instance != null);
        }

        profile = MultiplayerManager.Instance.Profile;
        profile.Changed += RefreshLabels;
        RefreshLabels();
    }

    private void RefreshLabels() {
        bool loaded = profile != null && profile.IsLoaded;
        if (levelProgressSlider != null)
            levelProgressSlider.SetValueWithoutNotify(loaded ? profile.XpIntoLevel : 0);
        SetValue(playerLevelText, loaded ? profile.Level : (int?)null);
        SetValue(xpIntoLevelText, loaded ? profile.XpIntoLevel : (int?)null);
        SetValue(xpToNextLevelText, loaded ? PlayerProfileManager.XpPerLevel - profile.XpIntoLevel : (int?)null);
        SetValue(graceText, loaded ? profile.Grace : (int?)null);
        SetValue(maliceText, loaded ? profile.Malice : (int?)null);
    }

    private static void SetValue(TMP_Text label, int? value) {
        if (label != null) label.text = value?.ToString() ?? "—";
    }

    private void OnDisable() {
        StopAllCoroutines();
        if (profile == null) return;
        profile.Changed -= RefreshLabels;
        profile = null;
    }
}
