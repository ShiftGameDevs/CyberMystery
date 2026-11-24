using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Strafe-style movement for a character with 4 directional walk animations
/// (forward, back, left, right). Uses the new Input System package.
///
/// Controls:
///   Keyboard: WASD / arrows to move, Left Shift to run, Space to jump
///   Gamepad:  left stick to move, left stick click to run, South button (A / Cross) to jump
///
/// The character always faces one direction (the camera's, or turned with the mouse)
/// and the script sends the movement direction, relative to where the character faces,
/// to the Animator as two floats for a 2D Freeform Directional blend tree:
///   MoveX  (-1 = left,  +1 = right)
///   MoveZ  (-1 = back,  +1 = forward)
///
/// Requires: CharacterController on this GameObject, and an Animator (here or on a child).
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    public enum FacingMode
    {
        CameraForward, // character turns to face where the camera looks (third-person orbit camera)
        Mouse          // moving the mouse left/right turns the character (camera parented to player)
    }

    [Header("Movement")]
    [SerializeField] private float walkSpeed = 2f;
    [SerializeField] private float backwardSpeed = 1.5f;   // walking backwards is usually slower
    [SerializeField] private float runSpeed = 5f;          // forward only
    [SerializeField] private float acceleration = 10f;

    [Header("Facing")]
    [SerializeField] private FacingMode facingMode = FacingMode.CameraForward;
    [SerializeField] private float turnSpeed = 540f;       // degrees/sec when facing the camera
    [SerializeField] private float mouseSensitivity = 3f;  // Mouse mode
    [SerializeField] private float gamepadTurnSpeed = 180f; // Mouse mode, right stick, degrees/sec
    [Tooltip("CameraForward mode only: turn only while moving, so you can orbit the camera around an idle character.")]
    [SerializeField] private bool onlyTurnWhileMoving = true;

    [Header("Gravity / Jump")]
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float jumpHeight = 1.2f;      // 0 disables jumping

    [Header("References")]
    [SerializeField] private Transform cameraTransform;    // empty = main camera
    [SerializeField] private Animator animator;            // empty = find in children
    [SerializeField] private string moveXParameter = "MoveX";
    [SerializeField] private string moveZParameter = "MoveZ";
    [SerializeField] private float animationDamping = 0.1f; // smooths blend tree changes

    private CharacterController controller;
    private Vector3 currentVelocity;   // horizontal, world space
    private float verticalVelocity;
    private int moveXHash, moveZHash;

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        if (animator != null) animator.applyRootMotion = false;

        moveXHash = Animator.StringToHash(moveXParameter);
        moveZHash = Animator.StringToHash(moveZParameter);

        if (facingMode == FacingMode.Mouse)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;
        Gamepad pad = Gamepad.current;

        // 1. Input
        Vector2 input = ReadMoveInput(kb, pad);
        bool isMoving = input.sqrMagnitude > 0.01f;
        bool runHeld = (kb != null && kb.leftShiftKey.isPressed) ||
                       (pad != null && pad.leftStickButton.isPressed);
        bool jumpPressed = (kb != null && kb.spaceKey.wasPressedThisFrame) ||
                           (pad != null && pad.buttonSouth.wasPressedThisFrame);

        // 2. Facing
        if (facingMode == FacingMode.Mouse)
        {
            float yaw = 0f;
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
                yaw += mouse.delta.ReadValue().x * mouseSensitivity * 0.05f;
            if (pad != null)
                yaw += pad.rightStick.ReadValue().x * gamepadTurnSpeed * Time.deltaTime;
            transform.Rotate(0f, yaw, 0f);

            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
        else if (cameraTransform != null && (isMoving || !onlyTurnWhileMoving))
        {
            Vector3 camForward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up);
            if (camForward.sqrMagnitude > 0.001f)
            {
                Quaternion target = Quaternion.LookRotation(camForward);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * Time.deltaTime);
            }
        }

        // 3. Speed depends on direction: forward can run, backward is slower
        float speed = walkSpeed;
        if (input.y < -0.1f) speed = backwardSpeed;
        else if (input.y > 0.1f && runHeld) speed = runSpeed;

        // 4. Desired velocity relative to the way the character faces
        Vector3 localMove = new Vector3(input.x, 0f, input.y);
        Vector3 targetVelocity = transform.TransformDirection(localMove) * speed;
        currentVelocity = Vector3.MoveTowards(currentVelocity, targetVelocity, acceleration * Time.deltaTime);

        // 5. Gravity / jump
        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        if (controller.isGrounded && jumpHeight > 0f && jumpPressed)
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        verticalVelocity += gravity * Time.deltaTime;

        // 6. Move
        controller.Move((currentVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);

        // 7. Animate: velocity in the character's local space, scaled so walking = 1
        if (animator != null)
        {
            Vector3 localVelocity = transform.InverseTransformDirection(currentVelocity) / walkSpeed;
            animator.SetFloat(moveXHash, localVelocity.x, animationDamping, Time.deltaTime);
            animator.SetFloat(moveZHash, localVelocity.z, animationDamping, Time.deltaTime);
        }
    }

    private static Vector2 ReadMoveInput(Keyboard kb, Gamepad pad)
    {
        Vector2 move = Vector2.zero;

        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
        }

        if (pad != null)
        {
            Vector2 stick = pad.leftStick.ReadValue();
            if (stick.sqrMagnitude > move.sqrMagnitude) move = stick;
        }

        return Vector2.ClampMagnitude(move, 1f);
    }
}