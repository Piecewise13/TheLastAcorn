using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Runs the end credits. Level 3's cliff trigger fades the screen to white and loads this scene
/// with the white <see cref="ScreenFader"/> cover still up. This swaps that cover for its own white
/// card (white-on-white, so the swap is invisible), shows a caption such as "To be continued..."
/// on the white, then fades the white away and the credit content in. Played on its own, the scene
/// starts on the same white card so the beat is identical.
/// </summary>
public class EndCreditSequence : MonoBehaviour
{
    [Tooltip("Everything shown in the credits (headshots, names, thanks note). Optional.")]
    [SerializeField] private CanvasGroup content;

    [Header("Caption on white")]
    [SerializeField] private string caption = "To be continued...";
    [SerializeField] private TMP_FontAsset captionFont;
    [SerializeField] private float captionSize = 64f;
    [SerializeField] private Color captionColor = new Color(0.20f, 0.14f, 0.09f, 1f);

    [Tooltip("Seconds of plain white before the caption appears.")]
    [SerializeField, Min(0f)] private float holdWhite = 0.6f;
    [SerializeField, Min(0f)] private float captionFadeIn = 1f;
    [SerializeField, Min(0f)] private float captionHold = 2.2f;
    [SerializeField, Min(0f)] private float captionFadeOut = 1f;

    [Tooltip("Seconds of plain white after the caption leaves.")]
    [SerializeField, Min(0f)] private float holdAfterCaption = 0.4f;

    [Header("Into the credits")]
    [Tooltip("Seconds for the white to clear.")]
    [SerializeField, Min(0f)] private float fadeFromWhite = 2f;

    [Tooltip("Seconds for the credit content to fade in, after the white clears.")]
    [SerializeField, Min(0f)] private float contentFadeIn = 1.5f;

    [Tooltip("Seconds the credits stay up before returning to the main menu. 0 stays forever.")]
    [SerializeField, Min(0f)] private float returnToMenuAfter;

    private Image white;
    private TextMeshProUGUI captionText;
    private bool revealing;

    private static EndCreditSequence current;

    /// <summary>
    /// Completes once the white starts clearing (or straight away if the scene has no sequence).
    /// Credit timelines and movers await this so their beats start when the scene becomes visible.
    /// </summary>
    public static UniTask WaitForReveal(CancellationToken cancellationToken) =>
        UniTask.WaitUntil(() => current == null || current.revealing, cancellationToken: cancellationToken);

    private void Awake()
    {
        current = this;
        BuildWhiteCard();
    }

    private void OnDestroy()
    {
        if (current == this) current = null;
    }

    private void Start()
    {
        Play(destroyCancellationToken).Forget();
    }

    private void BuildWhiteCard()
    {
        var canvasGo = new GameObject("White Card", typeof(RectTransform));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue - 1;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        var whiteGo = new GameObject("White", typeof(RectTransform));
        whiteGo.transform.SetParent(canvasGo.transform, false);
        white = whiteGo.AddComponent<Image>();
        white.color = Color.white;
        white.raycastTarget = false;
        Stretch(white.rectTransform);

        var textGo = new GameObject("Caption", typeof(RectTransform));
        textGo.transform.SetParent(canvasGo.transform, false);
        captionText = textGo.AddComponent<TextMeshProUGUI>();
        if (captionFont != null) captionText.font = captionFont;
        captionText.text = caption;
        captionText.fontSize = captionSize;
        captionText.alignment = TextAlignmentOptions.Center;
        captionText.raycastTarget = false;
        captionText.color = WithAlpha(captionColor, 0f);
        Stretch(captionText.rectTransform);
    }

    private async UniTask Play(CancellationToken cancellationToken)
    {
        if (content != null)
        {
            content.alpha = 0f;
        }

        // Our white card is up now; drop the cross-scene cover underneath it. White on white.
        ScreenFader.Instance.HideCoverInstant();

        await UniTask.WaitForSeconds(holdWhite, cancellationToken: cancellationToken);

        if (!string.IsNullOrEmpty(caption))
        {
            await Fade(a => captionText.color = WithAlpha(captionColor, a), 0f, 1f, captionFadeIn, cancellationToken);
            await UniTask.WaitForSeconds(captionHold, cancellationToken: cancellationToken);
            await Fade(a => captionText.color = WithAlpha(captionColor, a), 1f, 0f, captionFadeOut, cancellationToken);
            await UniTask.WaitForSeconds(holdAfterCaption, cancellationToken: cancellationToken);
        }

        revealing = true;
        await Fade(a => white.color = WithAlpha(Color.white, a), 1f, 0f, fadeFromWhite, cancellationToken);
        white.transform.parent.gameObject.SetActive(false);

        if (content != null)
        {
            await Fade(a => content.alpha = a, 0f, 1f, contentFadeIn, cancellationToken);
        }

        if (returnToMenuAfter > 0f)
        {
            await UniTask.WaitForSeconds(returnToMenuAfter, cancellationToken: cancellationToken);
            SceneLoader.LoadMainMenu();
        }
    }

    private static async UniTask Fade(System.Action<float> apply, float from, float to, float duration, CancellationToken cancellationToken)
    {
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            apply(Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / duration)));
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }

        apply(to);
    }

    private static Color WithAlpha(Color c, float a)
    {
        c.a = a;
        return c;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
