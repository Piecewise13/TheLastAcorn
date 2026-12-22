using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Moves the mother squirrel to any point in the level by herself: she plans a route over the
/// level (see <see cref="MotherNavGraph"/>) and then runs, climbs, jumps, leaps, drops and glides
/// along it, playing the matching animation and facing the way she is going.
/// <para>
/// She is moved directly, with no Rigidbody, along paths the planner has already checked against
/// the level. While she navigates, her Animator uses <see cref="navigationController"/>, which has
/// one state per movement and no transitions, so the animation always matches what she is doing.
/// <see cref="ReleaseControl"/> puts her original controller back for timeline cutscenes.
/// </para>
/// </summary>
[RequireComponent(typeof(Animator))]
[DisallowMultipleComponent]
public class MotherSquirrelMover : MonoBehaviour
{
    public const string IdleState = "Idle";
    public const string RunState = "Run";
    public const string JumpState = "Jump";
    public const string FallState = "Fall";
    public const string LandState = "Land";
    public const string GlideState = "Glide";
    public const string ClimbState = "Climb";
    public const string ClimbIdleState = "Climb Idle";

    [SerializeField] private MotherMoveProfile movement = new MotherMoveProfile();
    [SerializeField] private MotherNavSettings navigation = new MotherNavSettings();

    [Tooltip("Animator Controller with one state per movement and no transitions. Swapped in while " +
             "she navigates so timeline cutscenes keep her original controller.")]
    [SerializeField] private RuntimeAnimatorController navigationController;

    [Tooltip("A target counts as reached at any standing spot this close to it.")]
    [SerializeField, Min(0.5f)] private float arriveRadius = 2.5f;

    [Tooltip("Milliseconds per frame route planning may take. Planning spreads over frames beyond that.")]
    [SerializeField, Min(0.5f)] private float planningBudget = 6f;

    [Tooltip("Work out every jump and glide in the level in the background once she takes control, " +
             "so later routes plan instantly.")]
    [SerializeField] private bool warmUpInBackground = true;

    [Tooltip("Draw the current route in the Scene view.")]
    [SerializeField] private bool drawRoute = true;

    private Animator animator;
    private RuntimeAnimatorController originalController;
    private CancellationTokenSource moveCts;
    private CancellationTokenSource warmUpCts;
    private int currentNode = -1;
    private int moveId;
    private string currentAnimation;
    private float facing = 1f;
    private readonly List<int> goalNodes = new List<int>();
    private readonly List<int> prepareGoals = new List<int>();

    // One route search at a time: searches share the graph's scratch arrays.
    private bool searching;
    private CancellationTokenSource prepareCts;
    private bool preparing;
    private int preparingStart = -1;
    private Vector2 preparingTarget;
    private MotherRoute preparedRoute;
    private int preparedStart = -1;
    private Vector2 preparedTarget;
    private readonly List<Segment> segments = new List<Segment>();

    // Set by Redirect while she is moving: she switches to the new destination at the next node.
    private Vector2 destination;
    private bool redirectRequested;
    private readonly List<Vector2> routePreview = new List<Vector2>();

    public MotherNavGraph Graph { get; private set; }
    public MotherMoveProfile Movement => movement;
    public MotherNavSettings Navigation => navigation;
    public bool HasControl { get; private set; }
    public bool IsMoving { get; private set; }

    /// <summary>The move she is making right now, or null when standing or hanging still.</summary>
    public MotherMoveKind? CurrentMove { get; private set; }

    /// <summary>True while the current air move has her gliding.</summary>
    public bool IsGliding => currentAnimation == GlideState;

    public string CurrentAnimation => currentAnimation;

    /// <summary>+1 when she faces right, -1 when she faces left.</summary>
    public float Facing => facing;

    /// <summary>The route she is on or last finished. Null before her first move.</summary>
    public MotherRoute LastRoute { get; private set; }

    /// <summary>The graph node she is standing or hanging at, or -1 when unknown.</summary>
    public int CurrentNode => currentNode;

    /// <summary>Fired when she starts each move of a route.</summary>
    public event System.Action<MotherMoveKind, bool> MoveStarted;

    private void Reset()
    {
        navigation.ApplyDefaultLayers();
    }

    private void Awake()
    {
        animator = GetComponent<Animator>();
        navigation.ApplyDefaultLayers();
        facing = transform.localScale.x < 0f ? -1f : 1f;
    }

    private void OnDisable()
    {
        StopMoving();
        warmUpCts?.Cancel();
    }

    private void OnDestroy()
    {
        moveCts?.Dispose();
        warmUpCts?.Dispose();
        prepareCts?.Dispose();
    }

    #region Control

    /// <summary>
    /// Hands her to navigation: swaps in the navigation controller and builds the level graph the
    /// first time. Call when a cutscene that drives her ends.
    /// </summary>
    public void TakeControl()
    {
        if (HasControl) return;
        HasControl = true;

        originalController = animator.runtimeAnimatorController;
        if (navigationController != null)
        {
            animator.runtimeAnimatorController = navigationController;
        }
        else
        {
            Debug.LogWarning($"[{nameof(MotherSquirrelMover)}] No navigation controller assigned; her animations " +
                             "will follow the original controller's transitions.", this);
        }
        currentAnimation = null;

        // The timeline flips her with a negative scale; keep reading facing from it.
        facing = transform.localScale.x < 0f ? -1f : 1f;
        currentNode = -1;
        ClearPreparedRoute();
        EnsureGraph();
        PlayAnimation(IdleState);

        if (warmUpInBackground)
        {
            warmUpCts?.Cancel();
            warmUpCts?.Dispose();
            warmUpCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            WarmUp(warmUpCts.Token).Forget();
        }
    }

    /// <summary>Stops navigating and gives her original Animator Controller back, for cutscenes.</summary>
    public void ReleaseControl()
    {
        if (!HasControl) return;
        StopMoving();
        warmUpCts?.Cancel();
        ClearPreparedRoute();
        HasControl = false;
        animator.runtimeAnimatorController = originalController;
        currentAnimation = null;
        currentNode = -1;
    }

    /// <summary>Builds the level graph now if it isn't built yet.</summary>
    public void EnsureGraph()
    {
        if (Graph != null && Graph.IsBuilt) return;
        Graph = new MotherNavGraph(movement, navigation);
        Graph.Build();
        Debug.Log($"[{nameof(MotherSquirrelMover)}] Level graph: {Graph.SurfaceCount} standing spots, " +
                  $"{Graph.ClimbCount} grip points, built in {Graph.BuildMilliseconds:F0} ms.", this);
    }

    /// <summary>Throws the graph away so the next move rebuilds it, for when the level changes shape.</summary>
    public void RebuildGraph()
    {
        StopMoving();
        ClearPreparedRoute();
        Graph = null;
        currentNode = -1;
        EnsureGraph();
    }

    private async UniTask WarmUp(CancellationToken cancellationToken)
    {
        bool canceled = await Graph.WarmUpAsync(2f, cancellationToken).SuppressCancellationThrow();
        if (!canceled)
        {
            Debug.Log($"[{nameof(MotherSquirrelMover)}] Worked out {Graph.AirEdgesGenerated} jumps, falls " +
                      "and glides.", this);
        }
    }

    /// <summary>Cancels the move in progress. She stays where she is.</summary>
    public void StopMoving()
    {
        moveCts?.Cancel();
        moveCts?.Dispose();
        moveCts = null;
    }

    #endregion

    #region Moving

    /// <summary>
    /// Plans a route to the standing spots near <paramref name="target"/> and follows it.
    /// Returns true if she got there. If there is no way there, she goes as close as she can,
    /// logs a warning and returns false. A new call cancels the one in progress.
    /// </summary>
    public async UniTask<bool> MoveTo(Vector2 target, CancellationToken cancellationToken)
    {
        if (!HasControl) TakeControl();

        StopMoving();
        moveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, destroyCancellationToken);
        CancellationToken token = moveCts.Token;
        int move = ++moveId;

        IsMoving = true;
        destination = target;
        redirectRequested = false;
        try
        {
            await Localize(token);
            if (currentNode < 0)
            {
                Debug.LogWarning($"[{nameof(MotherSquirrelMover)}] She is nowhere on the level graph at " +
                                 $"{(Vector2)transform.position}; can't plan a route.", this);
                return false;
            }

            // Each pass plans from the node she is at. A Redirect ends the pass at the next node.
            while (true)
            {
                redirectRequested = false;
                target = destination;

                Graph.GoalNodesNear(target, arriveRadius, goalNodes);
                if (goalNodes.Count == 0)
                {
                    Debug.LogWarning($"[{nameof(MotherSquirrelMover)}] Nowhere to stand near {target}.", this);
                    Settle();
                    return false;
                }

                if (goalNodes.Contains(currentNode))
                {
                    Settle();
                    return true;
                }

                MotherRoute route = await TakeOrPlanRoute(target, token);
                if (redirectRequested) continue;

                LastRoute = route;
                if (!route.reachedGoal)
                {
                    Debug.LogWarning($"[{nameof(MotherSquirrelMover)}] No way to reach {target}; going as close as " +
                                     $"she can ({route.expanded} spots searched).", this);
                }

                if (await Follow(route, token, stopForRedirect: true)) continue;
                return route.reachedGoal;
            }
        }
        finally
        {
            // A newer MoveTo may have taken over while this one unwound from its cancellation.
            if (move == moveId)
            {
                IsMoving = false;
                CurrentMove = null;
            }
        }
    }

    /// <summary>
    /// Sends her to <paramref name="target"/>. Already moving, she finishes the move she is in (a
    /// jump or glide always lands first) and heads for the new target from the next spot she reaches.
    /// </summary>
    public void Redirect(Vector2 target)
    {
        if (IsMoving)
        {
            destination = target;
            redirectRequested = true;
            return;
        }
        MoveTo(target, destroyCancellationToken).Forget();
    }

    /// <summary>
    /// Plans the route from where she stands to <paramref name="target"/> in the background, so a
    /// later <see cref="MoveTo"/> to the same target starts straight away. The guide calls this
    /// while she waits for the player.
    /// </summary>
    public void PrepareRoute(Vector2 target)
    {
        if (!HasControl || IsMoving || currentNode < 0) return;

        prepareCts?.Cancel();
        prepareCts?.Dispose();
        prepareCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        Prepare(currentNode, target, prepareCts.Token).Forget();
    }

    private async UniTask Prepare(int start, Vector2 target, CancellationToken token)
    {
        preparing = true;
        preparingStart = start;
        preparingTarget = target;
        try
        {
            if (await UniTask.WaitUntil(() => !searching, cancellationToken: token).SuppressCancellationThrow()) return;

            Graph.GoalNodesNear(target, arriveRadius, prepareGoals);
            if (prepareGoals.Count == 0) return;

            searching = true;
            try
            {
                (bool canceled, MotherRoute route) = await Graph
                    .FindRouteAsync(start, prepareGoals, target, planningBudget, token)
                    .SuppressCancellationThrow();
                if (canceled) return;

                preparedRoute = route;
                preparedStart = start;
                preparedTarget = target;
            }
            finally
            {
                searching = false;
            }
        }
        finally
        {
            preparing = false;
        }
    }

    private void ClearPreparedRoute()
    {
        prepareCts?.Cancel();
        preparedRoute = null;
        preparedStart = -1;
    }

    private static bool SameTarget(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 0.0001f;

    /// <summary>The route prepared in the background if it fits, otherwise a fresh search.</summary>
    private async UniTask<MotherRoute> TakeOrPlanRoute(Vector2 target, CancellationToken token)
    {
        // A background plan for this exact trip that is still running: let it finish.
        if (preparing && preparingStart == currentNode && SameTarget(preparingTarget, target))
        {
            await UniTask.WaitUntil(() => !preparing, cancellationToken: token);
        }

        MotherRoute prepared = preparedRoute;
        bool fits = prepared != null && preparedStart == currentNode && SameTarget(preparedTarget, target);
        ClearPreparedRoute();
        if (fits) return prepared;

        await UniTask.WaitUntil(() => !searching, cancellationToken: token);
        searching = true;
        try
        {
            return await Graph.FindRouteAsync(currentNode, goalNodes, target, planningBudget, token);
        }
        finally
        {
            searching = false;
        }
    }

    /// <summary>
    /// Works out which graph node she is at. Close to a standing spot or a grip point she snaps to
    /// it; in mid-air she falls first, the same way the player would.
    /// </summary>
    private async UniTask Localize(CancellationToken token)
    {
        Vector2 pivot = transform.position;
        if (currentNode >= 0 && (Graph.Nodes[currentNode].pivot - pivot).sqrMagnitude < 0.01f) return;

        currentNode = -1;
        int surface = Graph.FindSurfaceNear(pivot + Vector2.down * movement.feetOffset, 1.5f, null);
        if (surface >= 0)
        {
            currentNode = surface;
            transform.position = WithZ(Graph.Nodes[surface].pivot);
            return;
        }

        int grip = Graph.ClimbNodeNear(pivot, navigation.climbSpacing);
        if (grip >= 0)
        {
            currentNode = grip;
            transform.position = WithZ(Graph.Nodes[grip].pivot);
            return;
        }

        if (Graph.TryFallFrom(pivot, out MotherNavEdge fall))
        {
            var route = new MotherRoute();
            route.nodes.Add(-1);
            route.nodes.Add(fall.to);
            route.edges.Add(fall);
            route.reachedGoal = true;
            await Follow(route, token);
            return;
        }

        // Last resort: somewhere the fall doesn't settle (out of the level, inside a rock).
        int nearest = Graph.FindSurfaceNear(pivot + Vector2.down * movement.feetOffset, 8f, null);
        if (nearest >= 0)
        {
            currentNode = nearest;
            transform.position = WithZ(Graph.Nodes[nearest].pivot);
        }
    }

    /// <summary>Plays a planned route to the end, frame by frame.</summary>
    /// <summary>
    /// Plays a route. With <paramref name="stopForRedirect"/>, a <see cref="Redirect"/> stops her at
    /// the next node she reaches (never in mid-air) and this returns true without settling.
    /// </summary>
    private async UniTask<bool> Follow(MotherRoute route, CancellationToken token, bool stopForRedirect = false)
    {
        BuildSegments(route);
        if (segments.Count == 0)
        {
            Settle();
            return false;
        }

        int index = 0;
        float time = 0f;
        StartSegment(segments[0]);
        Apply(segments[0], 0f);

        while (index < segments.Count)
        {
            await UniTask.Yield(PlayerLoopTiming.Update, token);
            time += Time.deltaTime;

            while (index < segments.Count && time >= segments[index].duration)
            {
                time -= segments[index].duration;
                Segment finished = segments[index];
                Apply(finished, finished.duration);
                if (finished.endNode >= 0) currentNode = finished.endNode;
                index++;
                if (stopForRedirect && redirectRequested && finished.endNode >= 0 && index < segments.Count) return true;
                if (index < segments.Count) StartSegment(segments[index]);
            }

            if (index < segments.Count) Apply(segments[index], time);
        }

        Settle();
        return false;
    }

    /// <summary>Idle pose for wherever she has stopped.</summary>
    private void Settle()
    {
        CurrentMove = null;
        bool onTrunk = currentNode >= 0 && Graph.Nodes[currentNode].kind == MotherNodeKind.Climb;
        PlayAnimation(onTrunk ? ClimbIdleState : IdleState);
        if (currentNode >= 0) transform.position = WithZ(Graph.Nodes[currentNode].pivot);
    }

    /// <summary>Turns her to face a world x position, for looking at the player while she waits.</summary>
    public void FaceTowards(float worldX)
    {
        float dx = worldX - transform.position.x;
        if (Mathf.Abs(dx) > 0.25f) SetFacing(Mathf.Sign(dx));
    }

    private enum SegmentType { Line, Air, Land }

    private struct Segment
    {
        public SegmentType type;
        public MotherMoveKind kind;
        public bool glides;
        public Vector2 from, to;
        public float duration;
        public string animation;
        public int endNode;
        public int airStart, airCount;
        /// <summary>Index of this flight's first step in airModes. A flight has one mode per step, so one fewer than points.</summary>
        public int modeStart;
    }

    private readonly List<Vector2> airPoints = new List<Vector2>(512);
    private readonly List<MotherAirMode> airModes = new List<MotherAirMode>(512);

    /// <summary>Turns a route into timed pieces: straight runs and climbs, flights, and landings.</summary>
    private void BuildSegments(MotherRoute route)
    {
        segments.Clear();
        airPoints.Clear();
        airModes.Clear();
        routePreview.Clear();
        var points = new List<Vector2>(256);
        var modes = new List<MotherAirMode>(256);

        for (int i = 0; i < route.edges.Count; i++)
        {
            MotherNavEdge edge = route.edges[i];
            int fromIndex = route.nodes[i];
            MotherNavNode to = Graph.Nodes[edge.to];
            Vector2 start = fromIndex >= 0 ? Graph.Nodes[fromIndex].pivot : (Vector2)transform.position;

            if (edge.kind == MotherMoveKind.Climb)
            {
                // The grip grid zigzags; climb in straight lines wherever the line stays on the trunk.
                while (i + 1 < route.edges.Count && route.edges[i + 1].kind == MotherMoveKind.Climb
                       && Graph.ClimbLineClear(start, Graph.Nodes[route.edges[i + 1].to].pivot))
                {
                    i++;
                    edge = route.edges[i];
                }
                to = Graph.Nodes[edge.to];
            }

            if (!edge.IsAir)
            {
                float speed = edge.kind == MotherMoveKind.Walk ? movement.runSpeed : movement.climbSpeed;
                float duration = Vector2.Distance(start, to.pivot) / speed;
                if (edge.kind == MotherMoveKind.Mount) duration = Mathf.Max(duration, 0.15f);

                segments.Add(new Segment
                {
                    type = SegmentType.Line,
                    kind = edge.kind,
                    from = start,
                    to = to.pivot,
                    duration = Mathf.Max(duration, 0.0001f),
                    animation = edge.kind == MotherMoveKind.Walk ? RunState : ClimbState,
                    endNode = edge.to,
                });
                routePreview.Add(start);
                routePreview.Add(to.pivot);
                continue;
            }

            Graph.Replay(edge.air, points, modes);
            int airStart = airPoints.Count;
            int modeStart = airModes.Count;
            airPoints.AddRange(points);
            airModes.AddRange(modes);
            segments.Add(new Segment
            {
                type = SegmentType.Air,
                kind = edge.kind,
                glides = edge.air.glides,
                from = points[0],
                to = points[points.Count - 1],
                duration = Mathf.Max(edge.air.steps * Graph.Dt, 0.0001f),
                endNode = -1,
                airStart = airStart,
                airCount = points.Count,
                modeStart = modeStart,
            });
            for (int p = 1; p < points.Count; p++)
            {
                routePreview.Add(points[p - 1]);
                routePreview.Add(points[p]);
            }

            // Touchdown: settle onto the spot (or grip) the flight was planned to end on.
            segments.Add(new Segment
            {
                type = SegmentType.Land,
                kind = edge.kind,
                from = points[points.Count - 1],
                to = to.pivot,
                duration = MotherNavGraph.LandDuration,
                animation = edge.air.endsInGrab ? ClimbState : LandState,
                endNode = edge.to,
            });
        }
    }

    private void StartSegment(Segment segment)
    {
        if (segment.type == SegmentType.Land) return;
        CurrentMove = segment.kind;
        MoveStarted?.Invoke(segment.kind, segment.glides);
    }

    private void Apply(Segment segment, float time)
    {
        float t = Mathf.Clamp01(time / segment.duration);

        switch (segment.type)
        {
            case SegmentType.Line:
            case SegmentType.Land:
            {
                Vector2 position = Vector2.Lerp(segment.from, segment.to, t);
                float dx = segment.to.x - segment.from.x;
                // Climbing straight up keeps the way she was facing; so does settling after a landing.
                if (segment.type == SegmentType.Line && Mathf.Abs(dx) > 0.001f) SetFacing(Mathf.Sign(dx));
                PlayAnimation(segment.animation);
                transform.position = WithZ(position);
                break;
            }
            case SegmentType.Air:
            {
                float stepFloat = t * (segment.airCount - 1);
                int step = Mathf.Min(Mathf.FloorToInt(stepFloat), segment.airCount - 2);
                float blend = stepFloat - step;
                Vector2 a = airPoints[segment.airStart + step];
                Vector2 b = airPoints[segment.airStart + step + 1];
                transform.position = WithZ(Vector2.Lerp(a, b, blend));

                if (Mathf.Abs(b.x - a.x) > 0.0005f) SetFacing(Mathf.Sign(b.x - a.x));

                MotherAirMode mode = airModes[segment.modeStart + step];
                PlayAnimation(mode switch
                {
                    MotherAirMode.Glide => GlideState,
                    MotherAirMode.Rise => JumpState,
                    _ => FallState,
                });
                break;
            }
        }
    }

    private void SetFacing(float sign)
    {
        facing = sign;
        Vector3 scale = transform.localScale;
        float magnitude = Mathf.Abs(scale.x);
        if (!Mathf.Approximately(scale.x, magnitude * sign))
        {
            scale.x = magnitude * sign;
            transform.localScale = scale;
        }
    }

    private void PlayAnimation(string state)
    {
        if (state == currentAnimation) return;
        currentAnimation = state;
        if (animator.runtimeAnimatorController != null) animator.Play(state, 0, 0f);
    }

    private Vector3 WithZ(Vector2 position) => new Vector3(position.x, position.y, transform.position.z);

    #endregion

    private void OnDrawGizmos()
    {
        if (!drawRoute || routePreview.Count < 2) return;
        Gizmos.color = new Color(1f, 0.55f, 0.1f, 0.9f);
        for (int i = 0; i + 1 < routePreview.Count; i += 2)
        {
            Gizmos.DrawLine(routePreview[i], routePreview[i + 1]);
        }
    }
}
