using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Shows and hides credit beats on a schedule. Each beat fades a target in (a CanvasGroup if it has
/// one, otherwise every SpriteRenderer under it), optionally sliding in from an offset and popping
/// its scale, holds, then fades out. A hold of 0 keeps the beat on screen for good.
/// </summary>
public class CreditsTimeline : MonoBehaviour
{
    [Serializable]
    public class Beat
    {
        public GameObject target;

        [Tooltip("Seconds after the scene starts.")]
        [Min(0f)] public float at;

        [Min(0f)] public float fadeIn = 1f;

        [Tooltip("Seconds fully visible. 0 = stays forever.")]
        [Min(0f)] public float hold = 4f;

        [Min(0f)] public float fadeOut = 1f;

        [Tooltip("Starts this far from its resting position and eases in.")]
        public Vector3 fromOffset;

        [Tooltip("Scale overshoot on arrival. 0 = no pop.")]
        [Min(0f)] public float pop;
    }

    [SerializeField] private Beat[] beats = Array.Empty<Beat>();

    private int beatsStillArriving;

    /// <summary>Completes once every beat has finished fading in.</summary>
    public UniTask WaitForAllShown(CancellationToken cancellationToken) =>
        UniTask.WaitUntil(() => beatsStillArriving == 0, cancellationToken: cancellationToken);

    private void Awake()
    {
        foreach (Beat beat in beats)
        {
            if (beat.target != null) beatsStillArriving++;
        }
    }

    private void Start()
    {
        foreach (Beat beat in beats)
        {
            if (beat.target == null) continue;
            SetAlpha(beat.target, 0f);
            PlayBeat(beat, destroyCancellationToken).Forget();
        }
    }

    private async UniTask PlayBeat(Beat beat, CancellationToken cancellationToken)
    {
        Transform t = beat.target.transform;
        Vector3 rest = t.localPosition;
        Vector3 restScale = t.localScale;

        await EndCreditSequence.WaitForReveal(cancellationToken);
        await UniTask.WaitForSeconds(beat.at, cancellationToken: cancellationToken);

        float elapsed = 0f;
        while (elapsed < beat.fadeIn)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.Clamp01(elapsed / Mathf.Max(beat.fadeIn, 0.0001f));
            float eased = 1f - Mathf.Pow(1f - k, 3f); // ease-out cubic

            SetAlpha(beat.target, k);
            t.localPosition = rest + beat.fromOffset * (1f - eased);
            if (beat.pop > 0f)
            {
                float overshoot = Mathf.Sin(k * Mathf.PI) * beat.pop;
                t.localScale = restScale * (eased + overshoot);
            }

            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }

        SetAlpha(beat.target, 1f);
        t.localPosition = rest;
        t.localScale = restScale;
        beatsStillArriving--;

        if (beat.hold <= 0f) return;

        await UniTask.WaitForSeconds(beat.hold, cancellationToken: cancellationToken);

        elapsed = 0f;
        while (elapsed < beat.fadeOut)
        {
            elapsed += Time.deltaTime;
            SetAlpha(beat.target, 1f - Mathf.Clamp01(elapsed / Mathf.Max(beat.fadeOut, 0.0001f)));
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }

        SetAlpha(beat.target, 0f);
    }

    private static void SetAlpha(GameObject target, float alpha)
    {
        if (target.TryGetComponent(out CanvasGroup group))
        {
            group.alpha = alpha;
            return;
        }

        foreach (SpriteRenderer sr in target.GetComponentsInChildren<SpriteRenderer>(true))
        {
            Color c = sr.color;
            c.a = alpha;
            sr.color = c;
        }
    }
}
