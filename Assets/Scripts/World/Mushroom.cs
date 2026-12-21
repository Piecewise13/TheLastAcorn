using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using MoreMountains.Feedbacks;
using Player;
using UnityEngine;

public class Mushroom : MonoBehaviour
{
    [SerializeField] private Animator animator = null!;
    [SerializeField] private float bounceForce = 15f;
    [SerializeField] private CircleCollider2D bounceCollider = null!;

    [Tooltip("How much the hit point tilts the bounce away from straight up. 0 = always straight up, " +
             "1 = full angle from the mushroom center to the player.")]
    [SerializeField, Range(0f, 1f)] private float directionInfluence = 0.35f;

    [Tooltip("Largest tilt from straight up, in degrees, no matter where the player hits.")]
    [SerializeField, Range(0f, 89f)] private float maxBounceAngle = 30f;

    [Tooltip("Seconds after the bounce that side input is ignored. The lock also ends at the top " +
             "of the bounce if that comes first.")]
    [SerializeField, Min(0f)] private float horizontalLockDuration = 0.25f;

    [Header("Glow Effects")] 
    [SerializeField]private float glowDuration;
    private float glowTimer;
    private bool isGlowLocked;

    [Header("Feedback")] 
    [SerializeField] private MMF_Player onBounceFeedback = null!;
    [SerializeField] private MMF_Player enterGlowFeedback = null!;
    [SerializeField] private MMF_Player onExitGlow;
    [SerializeField] private SatiePlayer mushroomSFX;
    
    void Start()
    {
        animator = GetComponent<Animator>();
        if (animator == null) Debug.LogError("Animator component not found on Mushroom object.");
    }

    void OnTriggerEnter2D(Collider2D collision)
    {
        if (!collision.gameObject.CompareTag("Player")) return;
        // The boing: the mushroom's own player where one is wired, else one of the three boings by name.
        if (mushroomSFX != null) mushroomSFX.Play();
        else SatieAudio.PlayOnce("boing_" + UnityEngine.Random.Range(1, 4), 1f);
       
       onBounceFeedback.PlayFeedbacks();

       var bounceDir = GetBounceDirection(collision.gameObject.transform.position);
       //StartGlow();
       LaunchPlayer(collision.gameObject.transform.root.gameObject, bounceDir);
    }

    private void Update()
    {
        if (isGlowLocked)
        {
           // EvaulateGlow();
        }
    }

    private async UniTask EvaulateGlow()
    {
        if (glowTimer <= 0)
        {
            await onExitGlow.PlayFeedbacksAsync(destroyCancellationToken);
            animator.SetTrigger("Normal");
            isGlowLocked = false;
            return;
        }

        glowTimer -= Time.deltaTime;
    }

    private void StartGlow()
    {
        if (!isGlowLocked)
        {
            isGlowLocked = true;
            enterGlowFeedback.PlayFeedbacks();
            return;
        }
        
        glowTimer = glowDuration;
    }

    /// <summary>
    /// Straight up, tilted toward the side the player hit on. The tilt is the center-to-player angle
    /// scaled by directionInfluence and capped at maxBounceAngle, so the bounce always goes upward.
    /// </summary>
    private Vector2 GetBounceDirection(Vector3 playerPosition)
    {
        Vector2 fromCenter = playerPosition - bounceCollider.bounds.center;
        if (fromCenter.sqrMagnitude < 0.0001f) return Vector2.up;

        // Negative = hit on the right, positive = hit on the left (degrees from up, counterclockwise).
        float hitAngle = Vector2.SignedAngle(Vector2.up, fromCenter);
        float tilt = Mathf.Clamp(hitAngle * directionInfluence, -maxBounceAngle, maxBounceAngle);
        return Quaternion.Euler(0f, 0f, tilt) * Vector2.up;
    }

    private void LaunchPlayer(GameObject player, Vector3 bounceDir)
    {
        
        var move = player.GetComponentInChildren<PlayerMoveManager>();
        if (move == null) return;
        move.MushroomBounce(bounceForce, horizontalLockDuration, bounceDir);
    }
}
