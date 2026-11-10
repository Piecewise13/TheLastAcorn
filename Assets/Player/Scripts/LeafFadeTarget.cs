using UnityEngine;

/// <summary>
/// Publishes this object's position as the centre of the foreground-leaf fade. Leaves drawn with the
/// "Leaf Player Fade" shader thin out within a radius of it, so the player stays visible under the
/// canopy. One global is enough because there is one player; the shader's own material holds the
/// radius, softness and minimum opacity, so tuning happens on the material, not here.
///
/// The global's w is 1 while this is enabled and 0 once it is not, which the shader reads as "no
/// target" and draws the leaves fully opaque, so a scene without a player never shows a stray hole.
/// </summary>
[DefaultExecutionOrder(1000)]
public class LeafFadeTarget : MonoBehaviour
{
    private static readonly int FadeCenterId = Shader.PropertyToID("_LeafFadeCenter");

    [Tooltip("World-space nudge from this transform's pivot to where the fade should centre, e.g. " +
             "up to the middle of the body if the pivot sits at the feet.")]
    [SerializeField] private Vector2 offset = Vector2.zero;

    private void OnEnable()
    {
        Publish();
    }

    // Late so the fade follows the position movement settled on this frame.
    private void LateUpdate()
    {
        Publish();
    }

    private void OnDisable()
    {
        Shader.SetGlobalVector(FadeCenterId, Vector4.zero);
    }

    private void Publish()
    {
        Vector2 center = (Vector2)transform.position + offset;
        Shader.SetGlobalVector(FadeCenterId, new Vector4(center.x, center.y, 0f, 1f));
    }
}
