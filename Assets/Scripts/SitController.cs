using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using Yarn.Unity;

/// <summary>
/// Press F (or gamepad North button: Y / Triangle) to sit down, press it again to stand up.
///
/// - Sets an Animator bool "IsSitting" so the Animator can play the sit animation.
/// - Turns off PlayerMovement while sitting so the character can't walk away mid-sit.
/// - If a SitSpot (a stool) is within range, the character is moved onto it first.
///   With "Require Sit Spot" off, the character can also sit anywhere.
/// - Sitting on a SitSpot that has a Dialogue Node starts that Yarn dialogue. While the
///   dialogue runs, the player can't move, the camera stops turning and the mouse is free
///   to click the dialogue choices.
/// - The Yarn command <<stand_up>> makes the character stand up.
///
/// Put this on the same object as PlayerMovement (your Player).
/// </summary>
public class SitController : MonoBehaviour
{
    [Header("Input")]
    [SerializeField] private Key sitKey = Key.F;

    [Header("Animator")]
    [SerializeField] private Animator animator;              // empty = find in children
    [SerializeField] private string sittingParameter = "IsSitting";

    [Header("Stools")]
    [SerializeField] private float sitRange = 1.5f;          // how close you must be to a stool
    [SerializeField] private bool requireSitSpot = true;     // off = can sit anywhere
    [SerializeField] private float snapTime = 0.3f;          // seconds to slide onto the stool

    [Header("Timing")]
    [Tooltip("Seconds to wait after standing up before you can walk (length of the stand-up animation).")]
    [SerializeField] private float standUpTime = 1f;

    [Header("Step away after standing")]
    [Tooltip("How far to walk forward after standing up. 0 = don't step.")]
    [SerializeField] private float stepOutDistance = 0.6f;
    [SerializeField] private float stepOutSpeed = 1.5f;
    [Tooltip("Animator floats to set so the walk animation plays during the step (leave as-is for PlayerMovement).")]
    [SerializeField] private string moveXParameter = "MoveX";
    [SerializeField] private string moveZParameter = "MoveZ";

    [Header("Movement script to disable while sitting")]
    [SerializeField] private MonoBehaviour movementScript;   // empty = finds PlayerMovement

    [Header("Dialogue")]
    [SerializeField] private DialogueRunner dialogueRunner;  // empty = finds one in the scene
    [Tooltip("Camera script to pause during dialogue. Empty = finds ThirdPersonCamera on the main camera.")]
    [SerializeField] private MonoBehaviour cameraScript;
    [Tooltip("Seconds to wait after sitting before the dialogue appears.")]
    [SerializeField] private float dialogueDelay = 0.3f;
    [Tooltip("When the dialogue runs <<stand_up>>, end the conversation instead of continuing to the lines after it.")]
    [SerializeField] private bool endDialogueOnStandUp = true;

    public bool IsSitting { get; private set; }

    /// <summary>The stool the player is sitting on (null when standing).</summary>
    public SitSpot CurrentSpot { get; private set; }
    public bool InDialogue => dialogueRunner != null && dialogueRunner.IsDialogueRunning;

    private CharacterController controller;
    private int sittingHash;
    private bool busy;
    private Collider[] ignoredColliders = new Collider[0];
    private Transform model;                 // the visible model (Animator's object), if it's a child
    private Vector3 modelRestPosition;       // its normal local position
    private Vector3 modelSeatPosition;       // its local position while seated

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (movementScript == null) movementScript = GetComponent("PlayerMovement") as MonoBehaviour;
        if (dialogueRunner == null) dialogueRunner = FindAnyObjectByType<DialogueRunner>();
        if (cameraScript == null && Camera.main != null)
            cameraScript = Camera.main.GetComponent("ThirdPersonCamera") as MonoBehaviour;
        sittingHash = Animator.StringToHash(sittingParameter);

        if (animator != null && animator.transform != transform)
        {
            model = animator.transform;
            modelRestPosition = model.localPosition;
        }
    }

    // Yarn keeps command handlers in one global list shared by every scene, so the handler is
    // registered only once per game session and always forwards to the SitController that is
    // currently in the scene. (Registering per scene broke after reloading the scene.)
    private static SitController current;
    private static bool standUpRegistered;

    private void OnEnable()
    {
        current = this;
        if (!standUpRegistered)
        {
            // A lambda on purpose: Yarn treats a plain method on a component as an "instance"
            // command (<<stand_up ObjectName param>>), which would break <<stand_up V>>.
            ActionInvoker.AddCommandHandler("stand_up", new System.Action<string>(character =>
            {
                if (current != null) current.OnStandUpCommand(character);
            }));
            standUpRegistered = true;
        }
    }

    private void OnDisable()
    {
        if (current == this) current = null;
    }

    private bool wasInDialogue;

    private void Update()
    {
        // Notice when a conversation starts or ends (however it was started)
        bool inDialogue = InDialogue;
        if (inDialogue && !wasInDialogue) OnDialogueStarted();
        else if (!inDialogue && wasInDialogue) OnDialogueEnded();
        wasInDialogue = inDialogue;

        if (busy || inDialogue) return; // during dialogue, standing up is the dialogue's job

        bool pressed = (Keyboard.current != null && Keyboard.current[sitKey].wasPressedThisFrame) ||
                       (Gamepad.current != null && Gamepad.current.buttonNorth.wasPressedThisFrame);
        if (!pressed) return;

        if (IsSitting) StartCoroutine(StandUp());
        else
        {
            SitSpot spot = FindNearestSpot();
            if (spot != null || !requireSitSpot) StartCoroutine(SitDown(spot));
        }
    }

    // ---------------- Dialogue ----------------

    // <<stand_up V>> in Yarn. The name after the command is accepted but not used.
    private void OnStandUpCommand(string character)
    {
        StartCoroutine(StandUpWhenReady());
    }

    private IEnumerator StandUpWhenReady()
    {
        if (endDialogueOnStandUp && dialogueRunner != null)
        {
            yield return null;                    // let Yarn finish handling the command first
            if (dialogueRunner.IsDialogueRunning) dialogueRunner.Stop().Forget();
        }

        while (busy) yield return null;   // finish sitting down first if needed
        if (IsSitting) yield return StandUp();
    }

    private void OnDialogueStarted()
    {
        if (movementScript != null) movementScript.enabled = false;
        if (cameraScript != null) cameraScript.enabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnDialogueEnded()
    {
        if (cameraScript != null) cameraScript.enabled = true;   // click the game view to lock the mouse again
        if (!IsSitting && !busy && movementScript != null) movementScript.enabled = true;
    }

    private IEnumerator StartDialogueAfterDelay(string node)
    {
        yield return new WaitForSeconds(dialogueDelay);
        if (dialogueRunner != null && !dialogueRunner.IsDialogueRunning && IsSitting)
            dialogueRunner.RunDialogue(node).Forget();
    }

    // ---------------- Sitting ----------------

    private IEnumerator SitDown(SitSpot spot)
    {
        busy = true;
        IsSitting = true;
        if (movementScript != null) movementScript.enabled = false;

        // Start the sit-down animation right away so it plays while sliding onto the stool
        if (animator != null) animator.SetBool(sittingHash, true);

        // Slide onto the stool's sit point
        CurrentSpot = spot;
        if (spot != null)
        {
            // Stop the stool's colliders from shoving the character away when it stands up
            Transform stool = spot.transform.parent != null ? spot.transform.parent : spot.transform;
            ignoredColliders = stool.GetComponentsInChildren<Collider>();
            SetIgnoreStool(true);

            if (controller != null) controller.enabled = false; // lets us move the object directly
            Vector3 startPos = transform.position;
            Quaternion startRot = transform.rotation;

            // The Player (and its capsule) stays at floor height; only the model moves up/down
            Vector3 targetPos = new Vector3(spot.transform.position.x, startPos.y, spot.transform.position.z);
            float heightDiff = spot.transform.position.y - startPos.y;

            modelSeatPosition = modelRestPosition;
            if (model != null && model.parent != null)
                modelSeatPosition += model.parent.InverseTransformVector(Vector3.up * heightDiff);

            for (float t = 0f; t < snapTime; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / snapTime);
                transform.SetPositionAndRotation(
                    Vector3.Lerp(startPos, targetPos, k),
                    Quaternion.Slerp(startRot, spot.transform.rotation, k));
                if (model != null) model.localPosition = Vector3.Lerp(modelRestPosition, modelSeatPosition, k);
                yield return null;
            }
            transform.SetPositionAndRotation(targetPos, spot.transform.rotation);
            if (model != null) model.localPosition = modelSeatPosition;

            // Start this stool's conversation
            if (!string.IsNullOrEmpty(spot.dialogueNode) && !(spot.talkOnlyOnce && spot.hasTalked))
            {
                spot.hasTalked = true;
                StartCoroutine(StartDialogueAfterDelay(spot.dialogueNode));
            }
        }

        busy = false;
    }

    private IEnumerator StandUp()
    {
        busy = true;
        if (animator != null) animator.SetBool(sittingHash, false);

        // Ease the model back to its normal height while the stand-up animation plays
        Vector3 from = model != null ? model.localPosition : Vector3.zero;
        for (float t = 0f; t < standUpTime; t += Time.deltaTime)
        {
            if (model != null)
                model.localPosition = Vector3.Lerp(from, modelRestPosition, Mathf.SmoothStep(0f, 1f, t / standUpTime));
            yield return null;
        }
        if (model != null) model.localPosition = modelRestPosition;

        if (controller != null) controller.enabled = true;

        // Walk forward a little so the character ends up clear of the stool
        if (stepOutDistance > 0f && controller != null)
        {
            float walked = 0f;
            float maxWalk = stepOutDistance * 3f; // safety limit
            while (walked < maxWalk && (walked < stepOutDistance || TouchingStool()))
            {
                float step = stepOutSpeed * Time.deltaTime;
                controller.Move(transform.forward * step + Vector3.down * 2f * Time.deltaTime);
                walked += step;
                SetWalkAnimation(stepOutSpeed);
                yield return null;
            }
            SetWalkAnimation(0f);
        }

        // Stay frozen if the conversation is still going; OnDialogueEnded frees the player
        if (movementScript != null && !InDialogue) movementScript.enabled = true;
        IsSitting = false;
        CurrentSpot = null;
        busy = false;

        // Keep ignoring the stool until the character has walked clear of it
        while (TouchingStool()) yield return null;
        SetIgnoreStool(false);
        ignoredColliders = new Collider[0];
    }

    private void SetWalkAnimation(float speed)
    {
        if (animator == null) return;
        // Same scale PlayerMovement uses: 1 = normal walking speed (about 2 m/s)
        float z = speed / 2f;
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type != AnimatorControllerParameterType.Float) continue;
            if (p.name == moveZParameter) animator.SetFloat(moveZParameter, z, 0.1f, Time.deltaTime);
            else if (p.name == moveXParameter) animator.SetFloat(moveXParameter, 0f, 0.1f, Time.deltaTime);
        }
    }

    private void SetIgnoreStool(bool ignore)
    {
        if (controller == null) return;
        foreach (Collider c in ignoredColliders)
            if (c != null && c != controller) Physics.IgnoreCollision(controller, c, ignore);
    }

    private bool TouchingStool()
    {
        if (controller == null) return false;
        Bounds b = controller.bounds;
        foreach (Collider c in ignoredColliders)
            if (c != null && c.enabled && b.Intersects(c.bounds)) return true;
        return false;
    }

    private SitSpot FindNearestSpot()
    {
        SitSpot best = null;
        float bestDist = sitRange;
        foreach (SitSpot spot in SitSpot.All)
        {
            float d = Vector3.Distance(transform.position, spot.transform.position);
            if (d <= bestDist) { best = spot; bestDist = d; }
        }
        return best;
    }
}