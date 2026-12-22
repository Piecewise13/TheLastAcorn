using Player;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Playables;

/// <summary>
/// Keeps the mother squirrel just ahead of the player. Every <see cref="pollInterval"/> seconds it
/// picks the move point nearest the player among those to the player's right, and sends her there
/// when that changes. Walk back left and a point further left becomes the pick, so she comes back
/// with you. Move points are the children of <see cref="movePoints"/>.
///
/// While her cutscene timeline is playing (including a tutorial wait holding it at speed 0) the
/// timeline owns her; she starts following the moment it stops.
/// </summary>
[RequireComponent(typeof(MotherSquirrelMover))]
public class MotherSquirrelGuide : MonoBehaviour
{
    [Tooltip("The GameObject whose children are the places she can go.")]
    [SerializeField] private Transform movePoints;

    [Tooltip("Timeline that drives her in cutscenes. Found automatically: any director with a track bound to her.")]
    [SerializeField] private PlayableDirector cutscene;

    [Tooltip("A point must be at least this far right of the player to count, so she stays ahead of them.")]
    [FormerlySerializedAs("minDistance")]
    [Min(0f)] [SerializeField] private float minDistanceAhead = 0f;

    [Tooltip("Seconds between checks for the next point to the right of the player.")]
    [Min(0.02f)] [SerializeField] private float pollInterval = 0.2f;

    [Tooltip("A new point must stay the pick this long before she heads for it, so a player standing " +
             "right at a point doesn't flip her back and forth.")]
    [Min(0f)] [SerializeField] private float retargetDelay = 0.4f;

    [Tooltip("Turn to look at the player while standing at a point.")]
    [SerializeField] private bool facePlayerWhileWaiting = true;

    private MotherSquirrelMover mover;
    private Transform player;
    private float nextPoll;
    private Transform candidate;
    private float candidateSince;
    private Transform prepared;

    /// <summary>The point she is at or heading for. Null until she has one.</summary>
    public Transform CurrentPoint { get; private set; }

    private bool CutscenePlaying => cutscene != null && cutscene.state == PlayState.Playing;

    private void Awake()
    {
        mover = GetComponent<MotherSquirrelMover>();
        if (cutscene == null) cutscene = FindCutsceneDrivingHer();
    }

    private void OnEnable()
    {
        if (cutscene != null) cutscene.played += HandleCutscenePlayed;
    }

    private void OnDisable()
    {
        if (cutscene != null) cutscene.played -= HandleCutscenePlayed;
    }

    private void Update()
    {
        if (movePoints == null || CutscenePlaying || FindPlayer() == null) return;

        if (Time.time >= nextPoll)
        {
            nextPoll = Time.time + pollInterval;
            Poll();
        }

        if (!mover.IsMoving && mover.HasControl && facePlayerWhileWaiting) mover.FaceTowards(player.position.x);
    }

    private void Poll()
    {
        Transform pick = PickNextRightOf(player.position);

        // The player is past her point: she only moves forward from here, straight away. Without this,
        // a player hovering at the edge of Min Distance Ahead could pull her back and forth between two
        // points and leave her stuck.
        bool playerPassed = CurrentPoint != null && player.position.x > CurrentPoint.position.x;
        if (playerPassed && (pick == null || pick.position.x <= CurrentPoint.position.x))
            pick = PickNextRightOf(CurrentPoint.position, 0.01f);

        // No point far enough right of the player (they are past the last one): she stays where she is.
        if (pick == null || pick == CurrentPoint)
        {
            candidate = null;
            if (!mover.IsMoving) PrepareNextLeg();
            return;
        }

        if (pick != candidate)
        {
            candidate = pick;
            candidateSince = Time.time;
        }

        // The first point and forced forward moves go straight away; other changes wait out the delay.
        if (CurrentPoint != null && !playerPassed && Time.time - candidateSince < retargetDelay) return;

        CurrentPoint = pick;
        candidate = null;
        prepared = null;
        mover.Redirect(pick.position);
    }

    /// <summary>
    /// The next move point to the right of <paramref name="from"/>: the one with the smallest horizontal gap
    /// among those at least <paramref name="minAhead"/> (default: Min Distance Ahead) to its right.
    /// Points at the same x go to the one nearer in height. Null if there is none.
    /// </summary>
    public Transform PickNextRightOf(Vector2 from, float? minAhead = null)
    {
        float required = minAhead ?? minDistanceAhead;
        if (movePoints == null) return null;

        Transform best = null;
        float bestDistance = float.MaxValue;
        foreach (Transform point in movePoints)
        {
            if (!point.gameObject.activeInHierarchy) continue;

            Vector2 position = point.position;
            float ahead = position.x - from.x;
            if (ahead < required) continue;

            // Horizontal gap first; height only breaks ties between points at the same x.
            float distance = ahead + Mathf.Abs(position.y - from.y) * 0.001f;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = point;
            }
        }
        return best;
    }

    /// <summary>
    /// While she stands at a point, plans the route to the next point right of it in the background,
    /// so she sets off at once when the player moves on.
    /// </summary>
    private void PrepareNextLeg()
    {
        if (CurrentPoint == null) return;

        Transform next = PickNextRightOf(CurrentPoint.position, 0.01f);
        if (next == null || next == prepared) return;

        prepared = next;
        mover.PrepareRoute(next.position);
    }

    private void HandleCutscenePlayed(PlayableDirector director)
    {
        mover.ReleaseControl();
        CurrentPoint = null;
        candidate = null;
        prepared = null;
    }

    /// <summary>The timeline in the scene with a track bound to her, if any.</summary>
    private PlayableDirector FindCutsceneDrivingHer()
    {
        Animator animator = GetComponent<Animator>();
        foreach (PlayableDirector director in FindObjectsByType<PlayableDirector>(FindObjectsInactive.Exclude))
        {
            if (director.playableAsset == null) continue;
            foreach (PlayableBinding binding in director.playableAsset.outputs)
            {
                if (binding.sourceObject == null) continue;
                Object bound = director.GetGenericBinding(binding.sourceObject);
                if (bound == animator || bound == gameObject || bound == transform) return director;
            }
        }
        return null;
    }

    private Transform FindPlayer()
    {
        if (player != null) return player;

        GameObject playerObject = PlayerStateManager.Instance != null ? PlayerStateManager.Instance.playerGameObject : null;
        if (playerObject != null)
        {
            player = playerObject.transform;
            return player;
        }

        PlayerMoveManager move = FindAnyObjectByType<PlayerMoveManager>();
        if (move != null) player = move.transform;
        return player;
    }

    /// <summary>
    /// Play mode: stops her cutscene if it is playing and sends her straight to the point the poller
    /// would pick (nearest the player, to the player's right). Polling carries on from there.
    /// </summary>
    [NaughtyAttributes.Button("Debug: Start Navigation")]
    private void DebugStartNavigation()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning($"[{nameof(MotherSquirrelGuide)}] Enter Play mode first.", this);
            return;
        }
        if (movePoints == null)
        {
            Debug.LogWarning($"[{nameof(MotherSquirrelGuide)}] Assign Move Points first.", this);
            return;
        }
        if (FindPlayer() == null)
        {
            Debug.LogWarning($"[{nameof(MotherSquirrelGuide)}] No player in the scene.", this);
            return;
        }

        if (CutscenePlaying) cutscene.Stop();

        Transform pick = PickNextRightOf(player.position);
        if (pick == null)
        {
            Debug.LogWarning($"[{nameof(MotherSquirrelGuide)}] No move point to the right of the player.", this);
            return;
        }

        CurrentPoint = pick;
        candidate = null;
        prepared = null;
        nextPoll = Time.time + pollInterval;
        mover.Redirect(pick.position);
    }

    private void OnDrawGizmosSelected()
    {
        if (movePoints == null) return;
        foreach (Transform point in movePoints)
        {
            Gizmos.color = point == CurrentPoint ? Color.green : new Color(0.4f, 0.9f, 1f, 0.9f);
            Gizmos.DrawWireSphere(point.position, 0.6f);
        }
    }
}
