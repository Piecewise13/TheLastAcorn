using UnityEngine;

/// <summary>
/// Hands this trunk piece's painted moss to its material. Every trunk shares one MossMaterial, so
/// the mask and the sprite's patch of the sheet go through a <see cref="MaterialPropertyBlock"/>
/// instead of a material copy per trunk.
///
/// <para>The shader reads the mask through the sprite's own UVs, so rotation, scale, and flips
/// need no handling here: the UVs already move with the bark.</para>
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(MossMask))]
public class MossCoverage : MonoBehaviour
{
    private static readonly int MossMaskId = Shader.PropertyToID("_MossMask");
    private static readonly int MossMaskRectId = Shader.PropertyToID("_MossMaskRect");

    private MossMask mask;
    private SpriteRenderer spriteRenderer;
    private MaterialPropertyBlock block;

    private void OnEnable()
    {
        mask = GetComponent<MossMask>();
        spriteRenderer = mask.SpriteRenderer;
        block ??= new MaterialPropertyBlock();
        Push();
    }

    private void LateUpdate() => Push();

    private void OnDisable()
    {
        // Drop the block so turning the component off takes the moss with it.
        if (spriteRenderer != null) spriteRenderer.SetPropertyBlock(null);
    }

    private void Push()
    {
        Sprite sprite = spriteRenderer != null ? spriteRenderer.sprite : null;
        if (sprite == null) return;

        spriteRenderer.GetPropertyBlock(block);
        // A black mask is zero coverage everywhere, so the trunk draws bare without losing the paint.
        block.SetTexture(MossMaskId, DebugSettings.MossHidden ? Texture2D.blackTexture : mask.Texture);
        block.SetVector(MossMaskRectId, SheetRect(sprite));
        spriteRenderer.SetPropertyBlock(block);
    }

    /// <summary>The sprite's patch of its sheet in 0..1 UVs: xy is the bottom-left corner, zw the size.</summary>
    private static Vector4 SheetRect(Sprite sprite)
    {
        Rect rect = sprite.rect;
        float w = sprite.texture.width;
        float h = sprite.texture.height;
        return new Vector4(rect.x / w, rect.y / h, rect.width / w, rect.height / h);
    }
}
