using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Moves this transform from its start position by <see cref="travel"/> over <see cref="duration"/>
/// seconds, with an optional sine bob on top. Used in the credit prototypes for camera dollies,
/// the squirrel puppet and drifting props. Works in local space so it can ride a moving parent.
/// </summary>
public class CreditsMover : MonoBehaviour
{
    [Tooltip("Seconds to wait before moving.")]
    [SerializeField, Min(0f)] private float delay;

    [Tooltip("Local-space offset covered over the whole move.")]
    [SerializeField] private Vector3 travel = new Vector3(100f, 0f, 0f);

    [Tooltip("Seconds the move takes.")]
    [SerializeField, Min(0.01f)] private float duration = 30f;

    [Tooltip("Shape of the move over time (0..1 in, 0..1 out). Linear by default.")]
    [SerializeField] private AnimationCurve ease = AnimationCurve.Linear(0f, 0f, 1f, 1f);

    [Tooltip("Start over from the beginning when the move ends.")]
    [SerializeField] private bool loop;

    [Header("Bob")]
    [SerializeField] private Vector3 bobAmplitude;
    [SerializeField, Min(0f)] private float bobFrequency = 0.5f;

    [Header("Rotation sway (degrees around Z)")]
    [SerializeField] private float swayDegrees;
    [SerializeField, Min(0f)] private float swayFrequency = 0.5f;

    private Vector3 origin;
    private Quaternion originRotation;

    private void Start()
    {
        origin = transform.localPosition;
        originRotation = transform.localRotation;
        Run(destroyCancellationToken).Forget();
    }

    private async UniTask Run(CancellationToken cancellationToken)
    {
        float wobbleTime = 0f;

        await EndCreditSequence.WaitForReveal(cancellationToken);

        // Bob and sway run during the delay too, so props never sit dead still.
        float waited = 0f;
        while (waited < delay)
        {
            waited += Time.deltaTime;
            wobbleTime += Time.deltaTime;
            Apply(0f, wobbleTime);
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }

        do
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                wobbleTime += Time.deltaTime;
                Apply(ease.Evaluate(Mathf.Clamp01(elapsed / duration)), wobbleTime);
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        } while (loop);

        // Keep bobbing in place after the move ends.
        while (true)
        {
            wobbleTime += Time.deltaTime;
            Apply(ease.Evaluate(1f), wobbleTime);
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }
    }

    private void Apply(float t, float wobbleTime)
    {
        float wave = Mathf.Sin(wobbleTime * bobFrequency * Mathf.PI * 2f);
        transform.localPosition = origin + travel * t + bobAmplitude * wave;

        if (swayDegrees != 0f)
        {
            float sway = Mathf.Sin(wobbleTime * swayFrequency * Mathf.PI * 2f) * swayDegrees;
            transform.localRotation = originRotation * Quaternion.Euler(0f, 0f, sway);
        }
    }
}
