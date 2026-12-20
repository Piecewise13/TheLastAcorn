using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NaughtyAttributes;
using Player;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;

/// <summary>One branch the mother squirrel leads the player to, and what lets her move on from it.</summary>
[Serializable]
public class MotherGuideStop
{
    [Tooltip("A point on the branch she should go to. She stops at the standing spot nearest it.")]
    public Transform branchPoint;

    [Tooltip("She moves on once the player comes this close to her. 0 turns this off.")]
    [Min(0f)] public float releaseRadius = 8f;

    [Tooltip("Also move on once this tutorial step is completed.")]
    public bool releaseOnTutorialStep;

    [ShowIf(nameof(releaseOnTutorialStep)), AllowNesting]
    public TutorialManager.TutorialEvents tutorialStep;

    [Tooltip("Fires when she reaches the branch and starts waiting.")]
    public UnityEvent onArrived = new UnityEvent();

    [Tooltip("Fires when the player has done what she was waiting for, just before she moves on.")]
    public UnityEvent onReleased = new UnityEvent();
}

/// <summary>
/// Leads the player through a list of branches. For each stop the mother squirrel works out her
/// own way there (climbing, jumping, running along branches, gliding; see
/// <see cref="MotherSquirrelMover"/>), then waits on the branch, facing the player, until the player
/// does something: comes within the stop's release radius, completes its tutorial step, or
/// something calls <see cref="CompleteAction"/> (a UnityEvent on a trigger, a puzzle, ...).
/// <para>
/// Timeline cutscenes keep working: while <see cref="cutscene"/> plays she belongs to it, and the
/// guide takes over from wherever the timeline leaves her once it stops.
/// </para>
/// </summary>
[RequireComponent(typeof(MotherSquirrelMover))]
[DisallowMultipleComponent]
public class MotherSquirrelGuide : MonoBehaviour
{
    [SerializeField] private List<MotherGuideStop> stops = new List<MotherGuideStop>();

    [Tooltip("Timeline that drives her in cutscenes. The guide waits for it to stop, and steps aside " +
             "whenever it plays again.")]
    [SerializeField] private PlayableDirector cutscene;

    [Tooltip("Start leading as soon as the scene starts (after the cutscene, if one is set).")]
    [SerializeField] private bool startAutomatically = true;

    [Tooltip("Turn to look at the player while waiting on a branch.")]
    [SerializeField] private bool facePlayerWhileWaiting = true;

    [Header("Debug")]
    [Tooltip("Play mode: send her here with the button below.")]
    [SerializeField] private Transform debugTarget;

    private MotherSquirrelMover mover;
    private CancellationTokenSource runCts;
    private bool actionCompleted;
    private Transform player;

    /// <summary>Index of the stop she is heading to or waiting at.</summary>
    public int CurrentStop { get; private set; }

    /// <summary>True while she is on a stop's branch waiting for the player.</summary>
    public bool IsWaiting { get; private set; }

    /// <summary>True once she has been released from the last stop.</summary>
    public bool IsFinished { get; private set; }

    public IReadOnlyList<MotherGuideStop> Stops => stops;

    /// <summary>Fired with the stop index when she reaches a stop's branch.</summary>
    public event Action<int> Arrived;

    /// <summary>Fired with the stop index when the player releases her from a stop.</summary>
    public event Action<int> Released;

    private void Awake()
    {
        mover = GetComponent<MotherSquirrelMover>();

        // Without this the guide would take her over while her cutscene is still playing.
        if (cutscene == null) cutscene = FindCutsceneDrivingHer();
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
                UnityEngine.Object bound = director.GetGenericBinding(binding.sourceObject);
                if (bound == animator || bound == gameObject || bound == transform) return director;
            }
        }
        return null;
    }

    private void OnEnable()
    {
        if (cutscene != null)
        {
            cutscene.played += HandleCutscenePlayed;
            cutscene.stopped += HandleCutsceneStopped;
        }
    }

    private void OnDisable()
    {
        if (cutscene != null)
        {
            cutscene.played -= HandleCutscenePlayed;
            cutscene.stopped -= HandleCutsceneStopped;
        }
        CancelRun();
    }

    private void Start()
    {
        if (startAutomatically) Begin();
    }

    /// <summary>Starts (or resumes) leading from the current stop.</summary>
    public void Begin()
    {
        CancelRun();
        if (stops.Count == 0) return;

        runCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        Lead(runCts.Token).Forget();
    }

    /// <summary>
    /// Tells her the player has done what she was waiting for. Hook this to a UnityEvent (a
    /// trigger, a puzzle) to release her from the stop she is waiting at.
    /// </summary>
    public void CompleteAction()
    {
        actionCompleted = true;
    }

    /// <summary>Sends her to a point by herself, outside the stop list. Stops the guide's own run.</summary>
    public void GoTo(Vector2 point)
    {
        CancelRun();
        IsWaiting = false;
        mover.MoveTo(point, destroyCancellationToken).Forget();
    }

    private void CancelRun()
    {
        runCts?.Cancel();
        runCts?.Dispose();
        runCts = null;
        mover?.StopMoving();
        IsWaiting = false;
    }

    private void HandleCutscenePlayed(PlayableDirector director)
    {
        CancelRun();
        mover.ReleaseControl();
    }

    private void HandleCutsceneStopped(PlayableDirector director)
    {
        if (startAutomatically && !IsFinished) Begin();
    }

    private bool CutscenePlaying => cutscene != null && cutscene.state == PlayState.Playing;

    private async UniTask Lead(CancellationToken token)
    {
        // The timeline owns her until it stops (a tutorial wait holds it at speed 0, still playing).
        await UniTask.WaitUntil(() => !CutscenePlaying, cancellationToken: token);
        mover.TakeControl();

        while (CurrentStop < stops.Count)
        {
            MotherGuideStop stop = stops[CurrentStop];
            if (stop.branchPoint == null)
            {
                Debug.LogWarning($"[{nameof(MotherSquirrelGuide)}] Stop {CurrentStop} has no branch point; skipping it.", this);
                CurrentStop++;
                continue;
            }

            IsWaiting = false;
            bool reached = await mover.MoveTo(stop.branchPoint.position, token);
            if (!reached)
            {
                Debug.LogWarning($"[{nameof(MotherSquirrelGuide)}] Couldn't reach stop {CurrentStop} " +
                                 $"({stop.branchPoint.name}); waiting as close as she got.", this);
            }

            actionCompleted = false;
            IsWaiting = true;
            stop.onArrived.Invoke();
            Arrived?.Invoke(CurrentStop);

            // Plan the next leg while she waits, so she sets off the moment the player releases her.
            if (CurrentStop + 1 < stops.Count && stops[CurrentStop + 1].branchPoint != null)
            {
                mover.PrepareRoute(stops[CurrentStop + 1].branchPoint.position);
            }

            while (!IsReleased(stop))
            {
                if (facePlayerWhileWaiting && FindPlayer() != null) mover.FaceTowards(player.position.x);
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }

            IsWaiting = false;
            stop.onReleased.Invoke();
            Released?.Invoke(CurrentStop);
            CurrentStop++;
        }

        IsFinished = true;
    }

    private bool IsReleased(MotherGuideStop stop)
    {
        if (actionCompleted) return true;

        if (stop.releaseOnTutorialStep && TutorialManager.Instance != null
            && TutorialManager.Instance.IsStepCompleted(stop.tutorialStep))
        {
            return true;
        }

        if (stop.releaseRadius > 0f && FindPlayer() != null)
        {
            float distance = Vector2.Distance(player.position, transform.position);
            if (distance <= stop.releaseRadius) return true;
        }
        return false;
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

    [Button("Debug: Go To Debug Target")]
    private void DebugGoToTarget()
    {
        if (!Application.isPlaying || debugTarget == null)
        {
            Debug.LogWarning($"[{nameof(MotherSquirrelGuide)}] Enter Play mode and set a debug target first.", this);
            return;
        }
        GoTo(debugTarget.position);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.4f, 0.9f, 1f, 0.9f);
        Vector3 previous = transform.position;
        foreach (MotherGuideStop stop in stops)
        {
            if (stop.branchPoint == null) continue;
            Vector3 point = stop.branchPoint.position;
            Gizmos.DrawLine(previous, point);
            Gizmos.DrawWireSphere(point, 0.6f);
            if (stop.releaseRadius > 0f) Gizmos.DrawWireSphere(point, stop.releaseRadius);
            previous = point;
        }
    }
}
