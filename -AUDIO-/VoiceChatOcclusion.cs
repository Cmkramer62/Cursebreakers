using Dissonance.Audio.Playback;
using UnityEngine;

[DefaultExecutionOrder(10000)]
[RequireComponent(typeof(VoicePlayback))]
[RequireComponent(typeof(AudioSource))]
[RequireComponent(typeof(AudioLowPassFilter))]
public sealed class VoiceChatOcclusion : MonoBehaviour {
    [SerializeField, Min(1f)] private float maxDistance = 24f;
    [SerializeField, Min(0f)] private float minDistance = 1f;
    [SerializeField, Min(0.05f)] private float occlusionCheckInterval = 0.12f;
    [SerializeField, Min(0f)] private float listenerRayOffset = 0.15f;
    [SerializeField, Min(0f)] private float clearCutoffHz = 22000f;
    [SerializeField, Range(10f, 22000f)] private float occludedCutoffHz = 1200f;
    [SerializeField, Min(1f)] private float cutoffTransitionSpeed = 9000f;
    [SerializeField] private LayerMask occlusionLayers = (1 << 3) | (1 << 10);

    private readonly RaycastHit[] _raycastHits = new RaycastHit[32];
    private VoicePlayback _voicePlayback;
    private AudioSource _audioSource;
    private AudioLowPassFilter _lowPass;
    private AudioListener _listener;
    private float _nextOcclusionCheck;
    private float _targetCutoffHz = 22000f;

    private void Awake() {
        _voicePlayback = GetComponent<VoicePlayback>();
        _audioSource = GetComponent<AudioSource>();
        _lowPass = GetComponent<AudioLowPassFilter>();

        // The project's only voice blockers are these two layers.
        occlusionLayers = LayerMask.GetMask("Wall", "Ground");
        // Set the positional baseline once. Dissonance then owns spatialBlend
        // and can switch to 2D when a tracker or positional channel is absent.
        _audioSource.spatialBlend = 1f;
        ConfigureSpatialSource();
        _lowPass.cutoffFrequency = clearCutoffHz;
        _lowPass.enabled = false;
    }

    private void LateUpdate() {
        if(!_voicePlayback.IsSpeaking) {
            ClearOcclusion();
            return;
        }

        // A missing Dissonance tracker intentionally makes playback 2D. Do not
        // turn that zero-position fallback into an audible 3D source or raycast
        // toward the world origin.
        if(!_voicePlayback.AllowPositionalPlayback || _audioSource.spatialBlend <= 0.01f) {
            ClearOcclusion();
            return;
        }

        ConfigureSpatialSource();

        if(Time.unscaledTime >= _nextOcclusionCheck) {
            _nextOcclusionCheck = Time.unscaledTime + occlusionCheckInterval;
            _targetCutoffHz = IsOccluded() ? occludedCutoffHz : clearCutoffHz;
        }

        if(_targetCutoffHz < clearCutoffHz) {
            if(!_lowPass.enabled) _lowPass.enabled = true;
            _lowPass.cutoffFrequency = Mathf.MoveTowards(_lowPass.cutoffFrequency, _targetCutoffHz,
                cutoffTransitionSpeed * Time.unscaledDeltaTime);
        }
        else if(_lowPass.enabled) {
            _lowPass.cutoffFrequency = Mathf.MoveTowards(_lowPass.cutoffFrequency, clearCutoffHz,
                cutoffTransitionSpeed * Time.unscaledDeltaTime);
            if(_lowPass.cutoffFrequency >= clearCutoffHz - 1f) _lowPass.enabled = false;
        }
    }

    private void ClearOcclusion() {
        _targetCutoffHz = clearCutoffHz;
        _lowPass.enabled = false;
    }

    private void ConfigureSpatialSource() {
        _audioSource.minDistance = minDistance;
        _audioSource.maxDistance = Mathf.Max(maxDistance, minDistance);
        _audioSource.rolloffMode = AudioRolloffMode.Linear;
    }

    private bool IsOccluded() {
        if(_listener == null || !_listener.isActiveAndEnabled)
            _listener = FindAnyObjectByType<AudioListener>();
        if(_listener == null || !_listener.isActiveAndEnabled)
            return false;

        Vector3 toSpeaker = transform.position - _listener.transform.position;
        float distance = toSpeaker.magnitude;
        if(distance <= listenerRayOffset) return false;

        Vector3 direction = toSpeaker / distance;
        Vector3 origin = _listener.transform.position + direction * listenerRayOffset;
        int hitCount = Physics.RaycastNonAlloc(origin, direction, _raycastHits, distance - listenerRayOffset,
            occlusionLayers, QueryTriggerInteraction.Ignore);

        return hitCount > 0;
    }
}

