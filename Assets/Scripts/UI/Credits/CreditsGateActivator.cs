using System.Threading;
using Cysharp.Threading.Tasks;
using MoreMountains.Feedbacks;
using UnityEngine;

/// <summary>
/// The credits finale: once every credit has faded in, waits a beat, lights the cat totem by
/// playing its activate feedback, then starts the acorn rain. The totem's own <see cref="Gate"/>
/// component is left disabled in the credits scene, because its open sequence unlocks Glide on a
/// player that does not exist here.
/// </summary>
public class CreditsGateActivator : MonoBehaviour
{
    [SerializeField] private CreditsTimeline timeline;

    [Tooltip("The totem's activate feedback (the same MMF Player the Gate plays when it opens).")]
    [SerializeField] private MMF_Player activateFeedback;

    [SerializeField] private AcornRain acornRain;

    [Tooltip("Seconds after the last credit appears before the totem lights up.")]
    [SerializeField, Min(0f)] private float delayAfterAllShown = 2f;

    [Tooltip("Seconds after the totem starts lighting up before the rain begins. " +
             "Negative waits for the whole feedback to finish instead.")]
    [SerializeField] private float rainAfterActivate = 0.6f;

    [SerializeField] private CreditsQuitButton quitButton;

    [Tooltip("Seconds after the rain starts before the quit button fades in.")]
    [SerializeField, Min(0f)] private float quitButtonAfterRain = 4f;

    private void Start()
    {
        Run(destroyCancellationToken).Forget();
    }

    private async UniTask Run(CancellationToken cancellationToken)
    {
        await EndCreditSequence.WaitForReveal(cancellationToken);
        if (timeline != null)
        {
            await timeline.WaitForAllShown(cancellationToken);
        }

        await UniTask.WaitForSeconds(delayAfterAllShown, cancellationToken: cancellationToken);

        if (activateFeedback != null)
        {
            if (rainAfterActivate < 0f)
            {
                await activateFeedback.PlayFeedbacksAsync(cancellationToken);
            }
            else
            {
                activateFeedback.PlayFeedbacks();
                await UniTask.WaitForSeconds(rainAfterActivate, cancellationToken: cancellationToken);
            }
        }

        if (acornRain != null)
        {
            acornRain.StartRain();
        }

        if (quitButton != null)
        {
            await UniTask.WaitForSeconds(quitButtonAfterRain, cancellationToken: cancellationToken);
            quitButton.Show();
        }
    }
}
