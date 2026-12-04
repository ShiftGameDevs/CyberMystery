using System.Collections.Generic;
using UnityEngine;
using Yarn.Unity;

/// <summary>
/// Cinematic over-the-shoulder shot during conversations.
///
/// When a Yarn dialogue starts, the camera glides to a spot just behind and beside the
/// player's head, looking past their shoulder at whoever they're talking to (the SitSpot's
/// "Look At", or else the nearest other character), with a slightly narrower lens and a
/// gentle handheld drift. When the dialogue
/// ends it glides back to the normal third-person camera.
///
/// Put this on the Main Camera, next to ThirdPersonCamera.
/// </summary>
[DefaultExecutionOrder(500)] // after ThirdPersonCamera, so it can blend from wherever that put the camera
[RequireComponent(typeof(Camera))]
public class DialogueCamera : MonoBehaviour
{
    [Header("References (found automatically if empty)")]
    [SerializeField] private DialogueRunner dialogueRunner;
    [SerializeField] private SitController player;
    [Tooltip("Who to frame when the stool has no Look At set. Empty = the nearest other character.")]
    [SerializeField] private Transform defaultLookAt;
    [Tooltip("How far away the nearest other character can be to be picked automatically.")]
    [SerializeField] private float autoFindRadius = 6f;

    [Header("Framing")]
    [Tooltip("How far behind the player's head the camera sits.")]
    [SerializeField] private float distanceBehind = 1.1f;
    [Tooltip("How far to the side. Positive = over the right shoulder, negative = left.")]
    [SerializeField] private float shoulderOffset = 0.45f;
    [SerializeField] private float heightOffset = 0.12f;
    [Tooltip("0 = the other character dead centre. Higher pushes them towards the side, leaving room for the player's shoulder.")]
    [Range(0f, 0.6f)]
    [SerializeField] private float framingShift = 0.2f;
    [Tooltip("Narrower than gameplay for a more cinematic look.")]
    [SerializeField] private float fieldOfView = 38f;

    [Header("If a head can't be found")]
    [SerializeField] private float seatedHeadHeight = 1.15f;
    [SerializeField] private float standingHeadHeight = 1.6f;

    [Header("Motion")]
    [SerializeField] private float blendInTime = 0.9f;
    [SerializeField] private float blendOutTime = 0.6f;
    [Tooltip("Gentle handheld drift, in metres. 0 = locked off.")]
    [SerializeField] private float sway = 0.012f;

    [Header("Walls")]
    [Tooltip("What the camera shouldn't go through. Untick the Player layer.")]
    [SerializeField] private LayerMask obstacleLayers = ~(1 << 2);

    private Camera cam;
    private Behaviour thirdPersonCamera;
    private float weight;
    private float normalFov;
    private Vector3 frozenPos;
    private Quaternion frozenRot;
    private bool wasActive;
    private bool fovChanged;
    private Transform autoPartner;
    private readonly Dictionary<Transform, Transform> headCache = new Dictionary<Transform, Transform>();

    private void Awake()
    {
        cam = GetComponent<Camera>();
        thirdPersonCamera = GetComponent("ThirdPersonCamera") as Behaviour;
        if (dialogueRunner == null) dialogueRunner = FindAnyObjectByType<DialogueRunner>();
        if (player == null) player = FindAnyObjectByType<SitController>();
        normalFov = cam.fieldOfView;
    }

    private void LateUpdate()
    {
        bool active = dialogueRunner != null && dialogueRunner.IsDialogueRunning && player != null;

        // Remember where the camera was when the conversation began
        if (active && !wasActive && weight <= 0f)
        {
            frozenPos = transform.position;
            frozenRot = transform.rotation;
            normalFov = cam.fieldOfView;
            autoPartner = FindNearestCharacter();
        }
        wasActive = active;

        float duration = active ? blendInTime : blendOutTime;
        weight = Mathf.MoveTowards(weight, active ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, duration));
        if (weight <= 0f)
        {
            // Normal gameplay: put the lens back once, then leave the camera alone
            if (fovChanged) { cam.fieldOfView = normalFov; fovChanged = false; }
            return;
        }

        // Where gameplay would have the camera this frame. While the conversation runs the
        // third-person camera is paused, so use where it was when the conversation began.
        bool gameplayCamRunning = thirdPersonCamera != null && thirdPersonCamera.enabled;
        Vector3 fromPos = gameplayCamRunning ? transform.position : frozenPos;
        Quaternion fromRot = gameplayCamRunning ? transform.rotation : frozenRot;

        ComputeShot(out Vector3 shotPos, out Quaternion shotRot);

        float t = Mathf.SmoothStep(0f, 1f, weight);
        transform.SetPositionAndRotation(Vector3.Lerp(fromPos, shotPos, t), Quaternion.Slerp(fromRot, shotRot, t));
        cam.fieldOfView = Mathf.Lerp(normalFov, fieldOfView, t);
        fovChanged = true;
    }

    private void ComputeShot(out Vector3 position, out Quaternion rotation)
    {
        Transform playerT = player.transform;
        Vector3 head = HeadPosition(playerT, player.IsSitting ? seatedHeadHeight : standingHeadHeight);

        Transform partner = player.CurrentSpot != null && player.CurrentSpot.lookAt != null
            ? player.CurrentSpot.lookAt
            : defaultLookAt != null ? defaultLookAt : autoPartner;
        Vector3 target = partner != null
            ? HeadPosition(partner, seatedHeadHeight)
            : head + playerT.forward * 2f; // nobody to look at: just look ahead

        Vector3 dir = target - head;
        dir.y *= 0.5f; // keep the shot fairly level
        if (dir.sqrMagnitude < 0.0001f) dir = playerT.forward;
        dir.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;

        // Behind and beside the player's head
        Vector3 desired = head - dir * distanceBehind + right * shoulderOffset + Vector3.up * heightOffset;

        // Don't end up inside a wall
        Vector3 toCam = desired - head;
        float dist = toCam.magnitude;
        if (dist > 0.001f && Physics.SphereCast(head, 0.15f, toCam / dist, out RaycastHit hit, dist,
                                                 obstacleLayers, QueryTriggerInteraction.Ignore)
            && !hit.transform.IsChildOf(playerT))
        {
            desired = head + toCam / dist * Mathf.Max(0.2f, hit.distance);
        }

        // Gentle handheld drift
        float time = Time.time;
        if (sway > 0f)
        {
            desired += new Vector3(Mathf.PerlinNoise(time * 0.35f, 1.3f) - 0.5f,
                                   Mathf.PerlinNoise(time * 0.3f, 7.1f) - 0.5f,
                                   Mathf.PerlinNoise(time * 0.33f, 3.7f) - 0.5f) * (sway * 2f);
        }

        // Aim slightly towards the player's side so the other character sits off-centre
        Vector3 lookPoint = Vector3.Lerp(target, head, framingShift);
        position = desired;
        rotation = Quaternion.LookRotation(lookPoint - desired, Vector3.up);
    }

    /// <summary>The closest animated character that isn't the player.</summary>
    private Transform FindNearestCharacter()
    {
        Transform best = null;
        float bestDist = autoFindRadius;
        foreach (Animator anim in FindObjectsByType<Animator>(FindObjectsSortMode.None))
        {
            Transform t = anim.transform;
            if (t == player.transform || t.IsChildOf(player.transform) || !anim.gameObject.activeInHierarchy) continue;
            float d = Vector3.Distance(t.position, player.transform.position);
            if (d < bestDist) { bestDist = d; best = t; }
        }
        return best;
    }

    /// <summary>
    /// Best guess at a character's head: a humanoid head bone, a child called "...Head"
    /// (Mixamo rigs), the top of their mesh, or a fixed height above them.
    /// </summary>
    private Vector3 HeadPosition(Transform character, float fallbackHeight)
    {
        if (!headCache.TryGetValue(character, out Transform headBone))
        {
            headBone = null;
            Animator anim = character.GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman) headBone = anim.GetBoneTransform(HumanBodyBones.Head);
            if (headBone == null)
            {
                foreach (Transform t in character.GetComponentsInChildren<Transform>())
                    if (t.name.EndsWith("Head", System.StringComparison.OrdinalIgnoreCase)) { headBone = t; break; }
            }
            headCache[character] = headBone;
        }
        if (headBone != null) return headBone.position;

        // An empty "look here" object: use it exactly as placed
        Renderer rend = character.GetComponentInChildren<Renderer>();
        if (rend == null) return character.childCount == 0 ? character.position : character.position + Vector3.up * fallbackHeight;

        Bounds b = rend.bounds;
        return new Vector3(b.center.x, b.max.y - 0.12f, b.center.z);
    }
}