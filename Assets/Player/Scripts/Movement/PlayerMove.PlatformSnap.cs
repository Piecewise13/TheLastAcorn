using System.Collections.Generic;
using UnityEngine;

namespace Player
{
public partial class PlayerMoveManager : MonoBehaviour
{
    [Header("Platform Snap")]

    [Tooltip("Gap left under the feet after a snap. Must beat both colliders' contact offsets so the effector sees a fresh landing from above.")]
    [SerializeField, Min(0f)] private float platformSnapClearance = 0.05f;

    private readonly List<Collider2D> platformOverlaps = new List<Collider2D>();
    private readonly RaycastHit2D[] platformSnapHits = new RaycastHit2D[8];

    /// <summary>
    /// Lifts a falling player onto any one-way platform (the <see cref="noCollisionClimbLayer"/> layer)
    /// their body overlaps, such as a branch they end a climb or jump inside of.
    /// A PlatformEffector2D rejects a contact that begins inside the collider and keeps rejecting it
    /// until the two separate, so without this the player drops straight through. Moving them just
    /// above the top ends that contact; the next step's fall lands on it from above, which the
    /// effector accepts.
    /// </summary>
    private void SnapOntoOverlappedPlatform()
    {
        // Only a falling player: rising ones pass up through, grounded ones walking under a low
        // branch stay down, and glide/climb pass through on purpose.
        if (rb.linearVelocity.y > 0f) return;
        if (PlayerStateManager.Instance.CurrentState != PlayerState.Fall) return;

        // Overlap queries ignore effectors, so this finds the branch the physics contact is skipping.
        var filter = new ContactFilter2D();
        filter.SetLayerMask(noCollisionClimbLayer);
        filter.useTriggers = false;
        if (playerCollider.Overlap(filter, platformOverlaps) == 0) return;

        Bounds body = playerCollider.bounds;
        float feetY = body.min.y;
        float bestTopY = float.NegativeInfinity;

        foreach (Collider2D platform in platformOverlaps)
        {
            // Probe straight down at the body's middle and both sides, from above the platform, for its top.
            float startY = platform.bounds.max.y + 0.1f;
            float probeLength = startY - feetY + 0.1f;
            for (int i = -1; i <= 1; i++)
            {
                Vector2 start = new Vector2(body.center.x + i * body.extents.x * 0.8f, startY);
                int count = Physics2D.Raycast(start, Vector2.down, filter, platformSnapHits, probeLength);
                for (int h = 0; h < count; h++)
                {
                    RaycastHit2D hit = platformSnapHits[h];
                    if (hit.collider != platform) continue;
                    // Only stand-on-able tops count, never a steep end.
                    if (Vector2.Angle(hit.normal, Vector2.up) > maxGroundAngle) continue;
                    bestTopY = Mathf.Max(bestTopY, hit.point.y);
                }
            }
        }

        float sink = bestTopY - feetY;
        // No top found, or feet already resting on it (within contact offset).
        if (sink <= 0.02f) return;

        rb.position += Vector2.up * (sink + platformSnapClearance);
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
    }
}
}
