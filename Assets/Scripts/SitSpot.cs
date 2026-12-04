using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Marks a place the character can sit. Put this on an empty child of your stool,
/// positioned where the character's FEET should be when seated, with its blue (Z) arrow
/// pointing the way the character should face.
/// </summary>
public class SitSpot : MonoBehaviour
{
    public static readonly List<SitSpot> All = new List<SitSpot>();

    [Tooltip("Yarn node to start when the player sits here (e.g. \"Start\"). Leave empty for no dialogue.")]
    public string dialogueNode = "Start";

    [Tooltip("Who the player talks to here. The conversation camera frames this over the player's shoulder. " +
             "Use the NPC, or an empty object placed at the NPC's face for exact framing.")]
    public Transform lookAt;

    [Tooltip("Only start the dialogue the first time the player sits here.")]
    public bool talkOnlyOnce = false;

    [HideInInspector] public bool hasTalked;

    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, 0.15f);
        Gizmos.DrawRay(transform.position, transform.forward * 0.6f);
    }
}