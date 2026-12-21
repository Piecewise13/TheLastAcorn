using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Plays one clip, or one of a random set, through Satie. A looping clip is a loop that
/// is always running in Satie; this turns its volume up, down and off.
/// </summary>

public class SatiePlayer : MonoBehaviour
{
    [Header("Audio Settings")]
    public AudioClip audioClip;
    [Range(0f, 1f)] public float volume = 1f;
    [Range(-3f, 3f)] public float pitch = 1f;
    public bool loop = false;

    [Header("Randomisation")]
    public bool randomise = false;
    public Vector2 volumeRange = new Vector2(0.9f, 1f);
    public Vector2 pitchRange = new Vector2(0.95f, 1.05f);
    public AudioClip[] randomClips;

    [Header("Fade-in")]
    public bool fadeIn = false;
    public float fadeInSeconds = 1f;

    [Header("Delay")]
    public bool playWithDelay = false;
    public float delaySeconds = 0f;

    [Header("Cooldown")]
    public bool cooldown = true;
    public float cooldownSeconds = 0.25f;

    [Header("Ignore Time Scale")]
    [Tooltip("If true, audio playback and fades use unscaled time.")]
    public bool ignoreTimeScale = false;

    [Header("Fade Curves")]
    public FadeCurve fadeInCurve = FadeCurve.Smooth;
    public FadeCurve fadeOutCurve = FadeCurve.Smooth;

    [Header("3D Settings")]
    public bool spatialBlend = false;

    public bool playOnEnable = false;

    // The loop this player has running in Satie, and the volume and pitch it is at.
    AudioClip loopClip;
    float loopVolume;
    float loopPitch = 1f;
    CancellationTokenSource running;
    float nextPlayableTime = 0f;

    public enum FadeCurve { Linear, Smooth, Smoother, Exponential, Logarithmic }

    public void Play()
    {
        float now = ignoreTimeScale ? Time.unscaledTime : Time.time;
        if (cooldown && now < nextPlayableTime) return;
        nextPlayableTime = now + cooldownSeconds;
        PlayAudio(destroyCancellationToken).Forget();
    }

    public void FadeOut(float seconds = 1f)
    {
        if (loopClip == null) return;
        FadeTo(0f, seconds, fadeOutCurve, Restart()).Forget();
    }

    void OnEnable()
    {
        if (playOnEnable) Play();
    }

    void OnDisable()
    {
        running?.Cancel();
        SetLoopVolume(0f);
        loopClip = null;
    }

    async UniTaskVoid PlayAudio(CancellationToken destroyed)
    {
        if (audioClip == null && (randomClips == null || randomClips.Length == 0))
        {
            Debug.LogError("SatiePlayer: No audio clip assigned.");
            return;
        }

        if (playWithDelay && delaySeconds > 0f)
            await UniTask.Delay(System.TimeSpan.FromSeconds(delaySeconds), ignoreTimeScale, PlayerLoopTiming.Update, destroyed);

        float chosenVol = randomise ? Random.Range(volumeRange.x, volumeRange.y) : volume;
        float chosenPitch = randomise ? Random.Range(pitchRange.x, pitchRange.y) : pitch;

        AudioClip clip = (randomise && randomClips != null && randomClips.Length > 0)
            ? randomClips[Random.Range(0, randomClips.Length)]
            : audioClip;

        // A one-shot is fired and left to finish. Satie has no pitch or fade for a single fire.
        if (!loop)
        {
            SatieAudio.PlayOnce(clip, chosenVol);
            return;
        }

        CancellationToken ct = Restart();
        if (loopClip != clip) SetLoopVolume(0f);
        loopClip = clip;
        loopPitch = chosenPitch;

        if (fadeIn && fadeInSeconds > 0f)
        {
            SetLoopVolume(0f);
            await FadeTo(chosenVol, fadeInSeconds, fadeInCurve, ct);
        }
        else SetLoopVolume(chosenVol);
    }

    async UniTask FadeTo(float to, float seconds, FadeCurve curve, CancellationToken ct)
    {
        float from = loopVolume;
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += ignoreTimeScale ? Time.unscaledDeltaTime : Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / seconds);
            SetLoopVolume(Mathf.Lerp(from, to, ApplyCurve(t, curve)));
            await UniTask.Yield(PlayerLoopTiming.Update, ct);
        }

        SetLoopVolume(to);
    }

    void SetLoopVolume(float value)
    {
        loopVolume = value;
        if (loopClip != null) SatieAudio.SetLoop(loopClip, value, loopPitch);
    }

    // Cancels whatever fade is in flight and hands back a token for the next one.
    CancellationToken Restart()
    {
        running?.Cancel();
        running?.Dispose();
        running = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        return running.Token;
    }

    static float ApplyCurve(float x, FadeCurve curve)
    {
        switch (curve)
        {
            case FadeCurve.Linear: return x;
            case FadeCurve.Smooth: return x * x * (3f - 2f * x);
            case FadeCurve.Smoother: return x * x * x * (x * (x * 6f - 15f) + 10f);
            case FadeCurve.Exponential: return 1f - Mathf.Pow(2f, -10f * x);
            case FadeCurve.Logarithmic: return Mathf.Pow(10f, (x - 1f) * 3f);
            default: return x;
        }
    }
}
