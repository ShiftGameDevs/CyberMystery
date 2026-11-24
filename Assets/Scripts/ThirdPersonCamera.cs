using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Third-person camera that follows a target and orbits around it with the mouse
/// (or the gamepad right stick). Put this on the Main Camera and drag the Player into "Target".
///
/// Works with PlayerMovement set to Facing Mode = Camera Forward: the player walks
/// in the direction the camera is looking and strafes left/right.
///
/// Esc frees the cursor, left-click locks it again.
/// </summary>
public class ThirdPersonCamera : MonoBehaviour
{
    [Header("Target")]
    [SerializeField] private Transform target;
    [Tooltip("Point the camera looks at, measured up from the target's feet (around shoulder height).")]
    [SerializeField] private Vector3 targetOffset = new Vector3(0f, 1.5f, 0f);

    [Header("Distance")]
    [SerializeField] private float distance = 4f;
    [SerializeField] private float minDistance = 1.5f;
    [SerializeField] private float maxDistance = 8f;
    [SerializeField] private float zoomSpeed = 0.01f;      // mouse scroll wheel

    [Header("Rotation")]
    [SerializeField] private float mouseSensitivity = 0.15f;
    [SerializeField] private float gamepadSensitivity = 150f; // degrees/sec
    [SerializeField] private bool invertY = false;
    [SerializeField] private float minPitch = -30f;
    [SerializeField] private float maxPitch = 70f;

    [Header("Smoothing / Collision")]
    [SerializeField] private float followSmoothing = 15f;
    [Tooltip("Stops the camera going through walls. Set to Nothing to disable.")]
    [SerializeField] private LayerMask collisionLayers = ~0;
    [SerializeField] private float collisionRadius = 0.2f;

    private float yaw;
    private float pitch = 15f;
    private Vector3 smoothedFocus;

    private void Start()
    {
        if (target == null)
        {
            Debug.LogWarning("ThirdPersonCamera: no Target assigned. Drag your Player into the Target slot.");
            enabled = false;
            return;
        }

        yaw = target.eulerAngles.y;
        smoothedFocus = target.position + targetOffset;
        LockCursor(true);
    }

    private void LateUpdate()
    {
        Mouse mouse = Mouse.current;
        Gamepad pad = Gamepad.current;
        Keyboard kb = Keyboard.current;

        // Cursor lock / unlock
        if (kb != null && kb.escapeKey.wasPressedThisFrame) LockCursor(false);
        else if (mouse != null && mouse.leftButton.wasPressedThisFrame) LockCursor(true);

        // Orbit input
        Vector2 look = Vector2.zero;
        if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            look += mouse.delta.ReadValue() * mouseSensitivity;
        if (pad != null)
            look += pad.rightStick.ReadValue() * gamepadSensitivity * Time.deltaTime;

        yaw += look.x;
        pitch += invertY ? look.y : -look.y;
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

        // Zoom
        if (mouse != null)
        {
            float scroll = mouse.scroll.ReadValue().y;
            distance = Mathf.Clamp(distance - scroll * zoomSpeed, minDistance, maxDistance);
        }

        // Follow the target smoothly
        Vector3 focus = target.position + targetOffset;
        smoothedFocus = Vector3.Lerp(smoothedFocus, focus, 1f - Mathf.Exp(-followSmoothing * Time.deltaTime));

        // Place the camera behind the focus point
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 direction = rotation * Vector3.back;
        float actualDistance = distance;

        // Pull in if something is between the player and the camera
        if (Physics.SphereCast(smoothedFocus, collisionRadius, direction, out RaycastHit hit,
                               distance, collisionLayers, QueryTriggerInteraction.Ignore)
            && !hit.transform.IsChildOf(target))
        {
            actualDistance = Mathf.Max(hit.distance, 0.3f);
        }

        transform.SetPositionAndRotation(smoothedFocus + direction * actualDistance, rotation);
    }

    private static void LockCursor(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}