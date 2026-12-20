using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Player
{
public partial class PlayerMoveManager : MonoBehaviour
{
    

    [Header("Climb")]
    /// <summary>
    /// Distance to check for climbable objects.
    /// </summary>
    [SerializeField] private float climbCheckReach = 0.2f;

    /// <summary>
    /// LayerMask for identifying climbable objects.
    /// </summary>
    [SerializeField] private LayerMask climbableLayer;

    /// <summary>
    /// The layers the player passes through while climbing or gliding. Gliding uses
    /// Physics2D.IgnoreCollision instead, see SetGlidePlatformPassThrough.
    /// </summary>
    [SerializeField] private LayerMask noCollisionClimbLayer;

    /// <summary>
    /// Transform used as the origin for climb checking.
    /// </summary>
    [SerializeField] private Transform climbCheckOrigin;

    /// <summary>
    /// Maximum time allowed for climbing.
    /// </summary>
    [SerializeField] private float maxClimbTime;
    
    [SerializeField] private float baselineClimbSpeed, fastClimbSpeed;
    private float currentMaxClimbSpeed;
    private float currentClimbSpeed;

    [Range(0.01f, 3f)]
    [SerializeField] private float recoverSpeed = .25f;

    [SerializeField] private float climbRechargeDelay = 1f;

    [Tooltip("Attach cushion, in seconds, both ways. Early: hold attach a little before reaching a " +
             "climbable and it grabs as soon as one is in reach. Late: press a little after passing one " +
             "and the squirrel snaps back to where it last had it in reach. 0 turns it off.")]
    [SerializeField, Range(0f, 0.3f)] private float attachCushion = 0.1f;

    /// <summary>Time of the last attach press that didn't grab anything. Spent by StartClimb.</summary>
    private float attachPressTime = float.NegativeInfinity;

    /// <summary>Last physics step a climbable was in reach while not climbing.</summary>
    private float lastClimbReachTime = float.NegativeInfinity;

    /// <summary>Body position and climb check origin at <see cref="lastClimbReachTime"/>.</summary>
    private Vector2 lastClimbReachPosition, lastClimbReachOrigin;

    [Tooltip("Climb speed along a branch edge, as a fraction of normal climb speed. When a climb step " +
             "would run off the side, the squirrel slides up the edge's slope at this speed instead of stopping.")]
    [SerializeField, Range(0.1f, 1f)] private float edgeClimbSpeed = 0.75f;

    [Tooltip("While sliding along an edge, how fast the squirrel drifts back onto the branch, " +
             "as a fraction of climb speed.")]
    [SerializeField, Range(0f, 1f)] private float edgePull = 0.3f;

    /// <summary>
    /// The edge slide only runs when its direction points at least this much upward (unit vector y).
    /// Flatter than that is the top or end of a branch, where the climb should stop.
    /// </summary>
    private const float EdgeSlideMinUp = 0.2f;

    /// <summary>How far inside the branch to hold the squirrel when a slide overshoots a curving edge.</summary>
    private const float EdgeSkin = 0.02f;

    /// <summary>
    /// True when <paramref name="point"/> is on <paramref name="col"/>. OverlapPoint checks the exact
    /// shape, but ClosestPoint counts Physics2D's contact offset (0.1) as inside. In that strip the
    /// climb used to see "off the edge" with no outward direction and crawl at 20% speed, so either
    /// check saying inside counts.
    /// </summary>
    private static bool IsInsideClimbable(Collider2D col, Vector2 point)
    {
        return col.OverlapPoint(point) || (col.ClosestPoint(point) - point).sqrMagnitude < 1e-8f;
    }

    [Tooltip("Angle from straight up, in degrees, that a full sideways climb takes. Upward speed stays " +
             "the same, so wider angles cover more ground sideways. 45 matches the old diagonal.")]
    [SerializeField, Range(0f, 80f)] private float sideClimbAngle = 45f;

    /// <summary>
    /// Current elapsed climb time.
    /// </summary>
    private float climbTime;
    
    private float attachVelocity;

    [SerializeField] private AnimationCurve climbRechargeCurve;

    [Header("Moss")]
    [SerializeField] private bool isAttachedToMoss = false;

    [SerializeField] private float mossSlipSpeed;
    private float mossSlipAmount;

    [Tooltip("After leaving moss, the slide keeps going and halves in speed every this many seconds, " +
             "until the climb overtakes it.")]
    [SerializeField, Min(0.01f)] private float mossSlipHalfLife = 0.25f;

    [Tooltip("World units inside a painted moss edge before the slip starts. Keep it at or under 0.5 " +
             "(the climb's overlap radius) so a patch across two trunk pieces still reads as one.")]
    [SerializeField, Min(0f)] private float mossEdgeCushion = 0.3f;

    [Tooltip("How solid the painted moss must be to count, 0..1. Only matters at soft brush edges.")]
    [SerializeField, Range(0f, 1f)] private float mossThreshold = 0.5f;

    [Tooltip("Draw the moss cushion points in the Scene view: green on moss, red off it.")]
    [SerializeField] private bool drawMossCushion;

    private readonly List<MossMask> touchedMoss = new();

    // Slippery surface settings: when overlapping these layers while climbing the player will accelerate downward
    [Header("Slippery")]
    [SerializeField] private LayerMask slipperyLayer;
    [SerializeField] private float slipAcceleration = 8f; // units/s^2 downward while slipping
    private float currentSlipVelocity = 0f;


    /// <summary>
    /// Original local position of the graphic for shake effect reset.
    /// </summary>
    private Vector3 graphicOriginalLocalPos;





    /// <summary>
    /// Handles attach input for starting or stopping climbing.
    /// </summary>
    /// <param name="context">Input action callback context.</param>
    private void Attach(InputAction.CallbackContext context)
    {


        print("attach input: " + context.phase);

        // Prevent attaching if stunned
        if (PlayerStateManager.Instance.CurrentState == PlayerState.STUNNED)
        {
            return;
        }

        // Stop climbing if already climbing and button released
        if (PlayerStateManager.Instance.CurrentState == PlayerState.Climb && context.canceled)
        {
            StopClimb();
            return;
        }

        if (context.canceled)
        {
            return;
        }

        if (climbTime > maxClimbTime)
        {
            return;
        }

        if (TryAttach(climbCheckOrigin.position, transform.position))
        {
            return;
        }

        // Late press: a climbable was in reach a moment ago. Snap back there and grab it.
        if (Time.time - lastClimbReachTime <= attachCushion
            && TryAttach(lastClimbReachOrigin, lastClimbReachPosition))
        {
            return;
        }

        // Early press: remembered so UpdateAttachForgiveness can grab once something comes in reach.
        attachPressTime = Time.time;
    }

    /// <summary>
    /// Attaches to the closest climbable within climbCheckReach of <paramref name="origin"/>, moving
    /// the body from <paramref name="bodyPosition"/> toward it. False when nothing is in reach.
    /// </summary>
    private bool TryAttach(Vector2 origin, Vector2 bodyPosition)
    {
        // Find all climbable colliders in reach
        Collider2D[] climbableColliders = Physics2D.OverlapCircleAll(origin, climbCheckReach, climbableLayer);

        if (climbableColliders.Length == 0)
        {
            return false;
        }

        // Find the closest climbable collider to the player
        Collider2D closest = climbableColliders[0];
        float minDist = Vector2.Distance(bodyPosition, closest.ClosestPoint(bodyPosition));
        for (int i = 1; i < climbableColliders.Length; i++)
        {
            float dist = Vector2.Distance(bodyPosition, climbableColliders[i].ClosestPoint(bodyPosition));
            if (dist < minDist)
            {
                closest = climbableColliders[i];
                minDist = dist;
            }
        }

        // Land on the surface, not 20% of the way: Climb() drops the squirrel the next step if it's
        // more than 0.5 away, and attach reaches up to climbCheckReach.
        Vector2 edge = closest.ClosestPoint(bodyPosition);
        Vector2 toEdge = edge - bodyPosition;
        if (toEdge.sqrMagnitude > 1e-8f)
        {
            // ClosestPoint sits on the contact-offset outline, so step past it to be truly inside.
            float inset = Physics2D.defaultContactOffset + EdgeSkin;
            transform.position = edge + toEdge.normalized * inset;
        }
        else
        {
            transform.position = bodyPosition;
        }

        StartClimb();
        return true;
    }

    /// <summary>
    /// Runs each physics step while not climbing. Remembers the last spot a climbable was in reach
    /// (for late presses) and grabs on for an early press that's still held.
    /// </summary>
    private void UpdateAttachForgiveness()
    {
        if (attachCushion <= 0f)
        {
            return;
        }

        Vector2 origin = climbCheckOrigin.position;
        if (Physics2D.OverlapCircle(origin, climbCheckReach, climbableLayer) == null)
        {
            return;
        }

        lastClimbReachTime = Time.time;
        lastClimbReachPosition = transform.position;
        lastClimbReachOrigin = origin;

        // Must still be held: climbing only ends on the button's release, which would never come.
        bool earlyPressWaiting = Time.time - attachPressTime <= attachCushion && attachAction.IsPressed();
        if (earlyPressWaiting && climbTime <= maxClimbTime)
        {
            TryAttach(origin, transform.position);
        }
    }


    [SerializeField] private AnimationCurve climbSpeedAnimationCurve;



    /// <summary>
    /// Handles climbing movement and shake effect while climbing.
    /// </summary>
    private void Climb()
    {

        if (climbTime > maxClimbTime)
        {
            animator.SetTrigger("detachClimb");
            StopClimb();
            return;
        }

        climbTime += Time.deltaTime;
        effectsManager.UpdateClimbParticles(climbTime / maxClimbTime);
        effectsManager.UpdateClimbFatigueColor(climbTime / maxClimbTime);

        currentClimbSpeed = Mathf.Lerp(currentMaxClimbSpeed, 0, climbSpeedAnimationCurve.Evaluate(climbTime / maxClimbTime));

        rb.gravityScale = 0;
        rb.constraints = RigidbodyConstraints2D.FreezePosition | RigidbodyConstraints2D.FreezeRotation;

        Vector2 moveInput = moveAction.ReadValue<Vector2>();
        // Find all climbable colliders currently overlapping
        Collider2D[] overlappingColliders = Physics2D.OverlapCircleAll(transform.position, 0.5f, climbableLayer);

        if (overlappingColliders.Length == 0)
        {
            StopClimb();
            return;
        }

        effectsManager.ApplyClimbShake(climbTime / maxClimbTime);
        effectsManager.ControllerRumble(climbTime / maxClimbTime);

        climbEndTime = Time.time;

        // Calculate intended move location
        // Upward step is fixed; sideways is tan(angle) of it, so sideClimbAngle sets the diagonal.
        float climbStep = currentClimbSpeed * Time.deltaTime;
        float sideStep = moveInput.x * Mathf.Tan(sideClimbAngle * Mathf.Deg2Rad) * climbStep;
        Vector2 moveLocation = (Vector2)transform.position + new Vector2(sideStep, climbStep);
        Debug.DrawLine(transform.position, moveLocation, Color.red, 0.1f);

        // Check if moveLocation is still inside any climbable collider
        bool insideAny = false;

        isAttachedToMoss = IsOnMoss(transform.position, overlappingColliders);
        bool isOnSlippery = false;
        bool isOnNormalClimbable = false;

        foreach (var col in overlappingColliders)
        {
            // detect slippery layers by layer mask
            if ((slipperyLayer.value & (1 << col.gameObject.layer)) != 0)
            {
                isOnSlippery = true;
            }
            else
            {
                // any collider not on the slippery layer counts as normal climbable
                isOnNormalClimbable = true;
            }

            if (IsInsideClimbable(col, moveLocation))
            {
                insideAny = true;
            }
        }

        // If overlapping both slippery and normal climbable, treat as normal climb
        if (isOnNormalClimbable)
        {
            isOnSlippery = false;
        }


        if (isAttachedToMoss)
        {
            mossSlipAmount += Time.deltaTime * mossSlipSpeed;

            moveLocation -= Vector2.up * mossSlipAmount * Time.deltaTime;


            transform.position = moveLocation;
            return;
        }

        // Off the moss, the slide carries on and decays exponentially until the climb wins again.
        if (mossSlipAmount > 0f)
        {
            mossSlipAmount *= Mathf.Pow(0.5f, Time.deltaTime / mossSlipHalfLife);
            if (mossSlipAmount < 0.01f) mossSlipAmount = 0f;
            moveLocation -= Vector2.up * mossSlipAmount * Time.deltaTime;
        }

        // If on slippery surface while climbing, accelerate downward over time
        if (isOnSlippery)
        {
            // integrate slip velocity (v = v0 + a * dt)
            currentSlipVelocity += slipAcceleration * Time.deltaTime;
            // apply slip displacement (dy = v * dt)
            moveLocation += Vector2.down * currentSlipVelocity * Time.deltaTime;
        }
        else
        {
            // reset slip velocity when not on slippery
            currentSlipVelocity = 0f;
        }


        if (insideAny)
        {
            transform.position = moveLocation;
        }
        else
        {
            // Try to find the closest climbable collider to transition to
            Collider2D closest = null;
            float minDist = float.MaxValue;
            foreach (var col in overlappingColliders)
            {
                Vector2 closestPoint = col.ClosestPoint(moveLocation);
                float dist = Vector2.Distance(moveLocation, closestPoint);
                if (dist < minDist)
                {
                    minDist = dist;
                    closest = col;
                }
            }

            if (closest != null && minDist < 0.5f)
            {
                Vector2 position = transform.position;
                Vector2 targetPos = closest.ClosestPoint(moveLocation);
                Vector2 outward = moveLocation - targetPos;

                // Climb assist: the move ran off the side of the branch. Slide up along the edge's
                // slope instead of stalling, so slanted branches carry the climb at a slower pace.
                Vector2 outwardDir = outward.normalized;
                Vector2 along = new Vector2(-outwardDir.y, outwardDir.x);
                if (along.y < 0f) along = -along;

                if (outward.sqrMagnitude > 1e-8f && along.y > EdgeSlideMinUp)
                {
                    // Keep any moss or slippery slide already added to the step.
                    Vector2 slip = moveLocation - position - new Vector2(sideStep, climbStep);
                    Vector2 slid = position
                                 + (along * edgeClimbSpeed - outwardDir * edgePull) * climbStep
                                 + slip;

                    // A curving edge can still leave the branch: hold the squirrel just inside it.
                    if (Physics2D.OverlapPoint(slid, climbableLayer) == null)
                    {
                        Vector2 slidEdge = closest.ClosestPoint(slid);
                        Vector2 inward = slidEdge - slid;
                        if (inward.sqrMagnitude > 1e-8f) slid = slidEdge + inward.normalized * EdgeSkin;
                    }

                    transform.position = slid;
                }
                else
                {
                    // Smoothly move towards the edge of the next collider
                    transform.position = Vector2.Lerp(transform.position, targetPos, 0.2f);
                }
            }
            else
            {
                StopClimb();
            }
        }

        animator.SetBool("isClimbMoving", moveInput != Vector2.zero);
    }



    /// <summary>
    /// Matches the collider's platform exclusion to the current state, every physics step.
    /// Climb is latched by state rather than by StartClimb/StopClimb because the states that
    /// interrupt a climb — stun, lock, owl, vine — never reach StopClimb.
    /// </summary>
    private void SyncClimbCollisionExclusion()
    {
        int excluded = PlayerStateManager.Instance.CurrentState == PlayerState.Climb
            ? noCollisionClimbLayer.value
            : 0;

        if (playerCollider.excludeLayers.value != excluded)
        {
            playerCollider.excludeLayers = excluded;
        }
    }

    /// <summary>
    /// Starts climbing by updating state and pinning the body in place.
    /// Platform pass-through follows from the state, see SyncClimbCollisionExclusion.
    /// </summary>
    private void StartClimb()
    {
        // Store attach velocity for reward calculation
        attachVelocity = rb.linearVelocity.magnitude;

        currentMaxClimbSpeed = (attachVelocity >= glideSuperSpeedMin) ? fastClimbSpeed : baselineClimbSpeed;

        // Spend the buffered press so a leap doesn't re-grab, and climbing off the ground
        // doesn't leave an invisible ledge to jump from.
        attachPressTime = float.NegativeInfinity;
        lastGroundedTime = float.NegativeInfinity;


        PlayerStateManager.Instance.ChangeState(PlayerState.Climb);

        rb.gravityScale = 0;
        rb.constraints = RigidbodyConstraints2D.FreezePosition | RigidbodyConstraints2D.FreezeRotation;

        animator.SetBool("isClimbing", true);
        animator.SetBool("isGliding", false);
    }

    private static readonly Vector2[] MossCushionDirections =
        { Vector2.zero, Vector2.up, Vector2.down, Vector2.left, Vector2.right };

    /// <summary>
    /// True when the squirrel is far enough inside painted moss to slip: its centre and four points
    /// <see cref="mossEdgeCushion"/> out (up, down, left, right) must all be on moss. Each point takes
    /// the strongest reading across the trunk pieces being touched, so one patch can span pieces.
    /// </summary>
    private bool IsOnMoss(Vector2 center, Collider2D[] colliders)
    {
        // Recording toggle: with the moss hidden, it shouldn't make the player slip either.
        if (DebugSettings.MossHidden) return false;

        // TEMP, footage capture only: a white box tagged "Moss" slides too, with no cushion.
        // Delete this loop once the prototype shots are filmed.
        foreach (Collider2D col in colliders)
        {
            if (col.CompareTag("Moss")) return true;
        }

        touchedMoss.Clear();
        foreach (Collider2D col in colliders)
        {
            if (col.TryGetComponent(out MossMask mask) && mask.IsPainted) touchedMoss.Add(mask);
        }
        if (touchedMoss.Count == 0) return false;

        bool onMoss = true;
        foreach (Vector2 direction in MossCushionDirections)
        {
            Vector2 point = center + direction * mossEdgeCushion;
            bool pointOnMoss = MossAt(point) >= mossThreshold;

            if (drawMossCushion)
            {
                Debug.DrawLine(center, point + Vector2.right * 0.02f, pointOnMoss ? Color.green : Color.red);
            }
            else if (!pointOnMoss)
            {
                return false;
            }
            onMoss &= pointOnMoss;
        }
        return onMoss;
    }

    /// <summary>Strongest painted moss at a world point across the trunk pieces being touched.</summary>
    private float MossAt(Vector2 point)
    {
        float strongest = 0f;
        foreach (MossMask mask in touchedMoss)
        {
            strongest = Mathf.Max(strongest, mask.SampleWorld(point));
        }
        return strongest;
    }

    /// <summary>
    /// Stops climbing and resets relevant properties.
    /// </summary>
    public void StopClimb()
    {
        animator.SetBool("isClimbing", false);

        if (PlayerStateManager.Instance.CurrentState == PlayerState.Climb)
        {
            PlayerStateManager.Instance.ChangeState(PlayerState.Fall);
        }

        //Moss reset
        mossSlipAmount = 0;
        isAttachedToMoss = false;

        rb.gravityScale = 1;
        rb.constraints = RigidbodyConstraints2D.FreezeRotation;

        effectsManager.StopControllerRumble();

        // Reset graphic position when climb ends
        if (graphic != null)
            graphic.transform.localPosition = graphicOriginalLocalPos;

        // Require button release before next glide
        glideButtonReleasedSinceClimb = false;

        // reset slip velocity when climb ends
        currentSlipVelocity = 0f;
    }

    /// <summary>
    /// Sets the maximum time the player is allowed to climb before fatiguing.
    /// Used by the upgrade system.
    /// </summary>
    public void SetMaxClimbTime(float value)
    {
        maxClimbTime = value;
    }

    /// <summary>
    /// Sets the normal climb speed used by the Climb Skill upgrade.
    /// </summary>
    public void SetClimbSpeed(float value)
    {
        baselineClimbSpeed = value;
    }

    private void ResetClimb()
    {

        // Reset climb time and particle emission
        climbTime = 0;

        effectsManager.UpdateClimbFatigueColor(0);
        effectsManager.UpdateClimbParticles(0);

        // ensure slip velocity is cleared when resetting climb
        currentSlipVelocity = 0f;

    }

}
}
