using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// The button under the credits that ends the game. Hidden and unclickable until
/// <see cref="Show"/> fades it in (the credits gate does this a few seconds into the acorn rain).
/// Quits the app on desktop. WebGL builds cannot quit, so they go back to the first scene in the
/// build list (the main menu) instead.
/// </summary>
[RequireComponent(typeof(CanvasGroup))]
public class CreditsQuitButton : MonoBehaviour
{
    [SerializeField] private Button button;

    [SerializeField, Min(0f)] private float fadeIn = 0.8f;

    private CanvasGroup group;
    private bool shown;

    private void Awake()
    {
        group = GetComponent<CanvasGroup>();
        SetVisible(0f, false);

        if (button != null)
        {
            button.onClick.AddListener(Quit);
        }
    }

    /// <summary>Fades the button in and makes it clickable. Runs once.</summary>
    public void Show()
    {
        if (shown) return;
        shown = true;
        FadeIn(destroyCancellationToken).Forget();
    }

    private async UniTask FadeIn(CancellationToken cancellationToken)
    {
        float elapsed = 0f;
        while (elapsed < fadeIn)
        {
            elapsed += Time.deltaTime;
            group.alpha = Mathf.Clamp01(elapsed / Mathf.Max(fadeIn, 0.0001f));
            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }

        SetVisible(1f, true);
    }

    private void SetVisible(float alpha, bool clickable)
    {
        group.alpha = alpha;
        group.interactable = clickable;
        group.blocksRaycasts = clickable;
    }

    private void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#elif UNITY_WEBGL
        SceneManager.LoadScene(0);
#else
        Application.Quit();
#endif
    }
}
