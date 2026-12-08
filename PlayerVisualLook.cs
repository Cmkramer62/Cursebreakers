using UnityEngine;
using Unity.Netcode;

public class PlayerVisualLook : NetworkBehaviour {
    [Header("Character Rig")]
    [SerializeField] private Animator characterAnimator;

    [Header("Head Tracking")]
    [SerializeField] private float maxHeadYaw = 40f;
    [SerializeField] private float headTurnSpeed = 180f;


    [Header("Visual Body")]
    [SerializeField] private Transform skeletonRoot;


    private NetworkVariable<float> networkLookYaw = new NetworkVariable<float>(
        0f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner
    );
    private NetworkVariable<float> networkLookPitch = new NetworkVariable<float>(
        0f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner
    );

    private Transform visualHead;
    private Quaternion headInitialLocalRotation;
    private MouseLook localMouseLook;
    private float currentHeadYaw;
    private ClientNetworkAnimator networkAnimator;
    private Quaternion skeletonInitialWorldRotation;
    private float initialRootYaw;
    private float visualBodyYaw;
    [SerializeField] private float visualBodyTurnSpeed = 120f;
    [SerializeField] private float movingBodyTurnSpeed = 720f;

    [Header("Turn Animations")]
    [SerializeField] private float turnAnimationThreshold = 5f;
    private static readonly int TurnLeftHash = Animator.StringToHash("TurnLeft");
    private static readonly int TurnRightHash = Animator.StringToHash("TurnRight");
    private static readonly int IsTurningHash = Animator.StringToHash("IsTurning");
    private bool wasBodyTurning;

    [Header("Movement Detection")]
    [Tooltip("Horizontal speed in world units per second.")]
    [SerializeField] private float movementThreshold = 0.1f;
    private Vector3 previousRootPosition;
    public bool isVisuallyMoving;


    [SerializeField] private float maxHeadPitch = 75f;
    [SerializeField] private float headPitchSpeed = 180f;
    private float currentHeadPitch;

    public override void OnNetworkSpawn() {
        if(characterAnimator == null)
            characterAnimator = GetComponent<Animator>();
        networkAnimator = GetComponent<ClientNetworkAnimator>();

        if(characterAnimator != null &&
            characterAnimator.isHuman) {
            visualHead = characterAnimator.GetBoneTransform(
                HumanBodyBones.Head
            );
        }

        if(visualHead != null)
            headInitialLocalRotation = visualHead.localRotation;
        else
            Debug.LogWarning("PlayerVisualLook: Could not find the humanoid Head bone.", this);

        if(skeletonRoot == null) {
            Debug.LogWarning("PlayerVisualLook: Skeleton Root has not been assigned.", this);
            return;
        }

        initialRootYaw = transform.eulerAngles.y;
        visualBodyYaw = initialRootYaw;
        wasBodyTurning = false;

        skeletonInitialWorldRotation = skeletonRoot.rotation;

        previousRootPosition = transform.position;
        isVisuallyMoving = false;
    }

    private void Update() {
        if(!IsSpawned || !IsOwner || localMouseLook == null)
            return;

        networkLookYaw.Value = localMouseLook.LookYaw;
        networkLookPitch.Value = localMouseLook.LookPitch;
    }



    private void LateUpdate() {
        if(!IsSpawned || skeletonRoot == null || characterAnimator == null || Time.deltaTime <= 0f)
            return;

        // Movement Detection
        Vector3 currentRootPosition = transform.position;
        Vector3 positionDelta = currentRootPosition - previousRootPosition;
        positionDelta.y = 0f;
        isVisuallyMoving = positionDelta.sqrMagnitude / (Time.deltaTime * Time.deltaTime)
            > movementThreshold * movementThreshold;
        previousRootPosition = currentRootPosition;

        float lookYaw = networkLookYaw.Value;

        // How far is the camera from the visible body's facing direction?
        float relativeYaw = Mathf.DeltaAngle(visualBodyYaw, lookYaw);
        bool activeMovement = isVisuallyMoving || !characterAnimator.GetBool("Grounded")
            || characterAnimator.GetBool("Walking") || characterAnimator.GetBool("Sprinting")
            || characterAnimator.GetBool("LedgeHanging") || characterAnimator.GetBool("LedgeClimb")
            || characterAnimator.GetBool("WallHangFront") || characterAnimator.GetBool("WallRunningLeft")
            || characterAnimator.GetBool("WallRunningRight");
        bool turnInPlace = !activeMovement && !characterAnimator.GetBool("Dead")
            && Mathf.Abs(relativeYaw) > maxHeadYaw + (wasBodyTurning ? 0f : turnAnimationThreshold);

        // Only the owner writes animation parameters; NetworkAnimator replicates them.
        if(IsOwner) {
            if(turnInPlace && !wasBodyTurning && networkAnimator != null)
                networkAnimator.SetTrigger(relativeYaw < 0f ? TurnLeftHash : TurnRightHash);
            if(!turnInPlace && wasBodyTurning && networkAnimator != null) {
                networkAnimator.ResetTrigger(TurnLeftHash);
                networkAnimator.ResetTrigger(TurnRightHash);
            }
            characterAnimator.SetBool(IsTurningHash, turnInPlace);
        }
        wasBodyTurning = turnInPlace;

        // Turn the visible body only when the head reaches its limit.

        if(Mathf.Abs(relativeYaw) > maxHeadYaw || activeMovement) {

            float targetBodyYaw;
            if(activeMovement) {
                // While moving, face the direction the player is looking.
                targetBodyYaw = lookYaw;
            }
            else {
                // While stationary, turn only enough to keep the head within its limit.
                targetBodyYaw = lookYaw - Mathf.Sign(relativeYaw) * maxHeadYaw;
            }

            visualBodyYaw = Mathf.MoveTowardsAngle(
                visualBodyYaw,
                targetBodyYaw,
                (activeMovement ? movingBodyTurnSpeed : visualBodyTurnSpeed) * Time.deltaTime
            );
        }

        // The first-person owner's skeleton keeps its existing presentation.
        if(IsOwner) return;

        // Rotate the skeleton relative to its original world orientation,
        // independently of the networked root's changing yaw.
        float visualYawOffset = Mathf.DeltaAngle(
            initialRootYaw,
            visualBodyYaw
        );

        skeletonRoot.rotation =
            Quaternion.AngleAxis(visualYawOffset, Vector3.up)
            * skeletonInitialWorldRotation;

        // Calculate the head's yaw relative to the visible body's facing direction.
        float relativeHeadYaw = -Mathf.DeltaAngle(
            visualBodyYaw,
            networkLookYaw.Value
        );

        // Keep the head within its horizontal turning limit.
        float desiredHeadYaw = Mathf.Clamp(
            relativeHeadYaw,
            -maxHeadYaw,
            maxHeadYaw
        );

        // Smoothly rotate the head toward the desired angle.
        currentHeadYaw = Mathf.MoveTowardsAngle(
            currentHeadYaw,
            desiredHeadYaw,
            headTurnSpeed * Time.deltaTime
        );

        // Apply the yaw and pitch while preserving the head's original rig orientation.
        float desiredHeadPitch = Mathf.Clamp(
            networkLookPitch.Value,
            -maxHeadPitch,
            maxHeadPitch
        );

        currentHeadPitch = Mathf.MoveTowards(
            currentHeadPitch,
            desiredHeadPitch,
            headPitchSpeed * Time.deltaTime
        );

        if(visualHead == null) return;
        visualHead.localRotation =
            headInitialLocalRotation *
            Quaternion.Euler(
                currentHeadYaw,
                0f,
                currentHeadPitch
            );
    }


    public void SetLocalMouseLook(MouseLook mouseLook) {
        if(IsOwner)
            localMouseLook = mouseLook;
    }

    public float GetNetworkLookYaw() {
        return networkLookYaw.Value;
    }


}

