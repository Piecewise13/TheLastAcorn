using System;
using UnityEngine;

/// <summary>
/// Painted moss on one trunk piece: a grid of coverage values (0 = bare bark, 255 = full moss) laid
/// over the sprite's rectangle. The grid lives in sprite space, so the moss stays on the same patch
/// of bark however the piece is moved, rotated, scaled, or flipped.
///
/// <para><b>Mask UV:</b> (0,0) is the bottom-left corner of the sprite's rect and (1,1) the top-right,
/// before <c>flipX</c>/<c>flipY</c>. <see cref="LocalRect"/> gives that rect in the piece's local
/// units. Assumes the Sprite Renderer's Draw Mode is Simple.</para>
///
/// <para>Paint it with the Moss Brush (Tools &gt; The Last Acorn &gt; Moss Brush). Read it with
/// <see cref="Texture"/> (for a shader's <c>_MossMask</c>, coverage in every channel) or
/// <see cref="Sample"/> (0..1, for gameplay).</para>
///
/// <para>The cells are saved run-length encoded in one string, so a painted prefab instance adds a
/// single override instead of one per cell, and an unpainted mask costs nothing.</para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public class MossMask : MonoBehaviour
{
    [Tooltip("Sprite pixels per mask cell. Lower is finer and makes the scene file bigger.")]
    [SerializeField, Min(1)] private int spritePixelsPerCell = 4;

    [SerializeField, HideInInspector] private int width;
    [SerializeField, HideInInspector] private int height;
    [SerializeField, HideInInspector] private string encodedCells = "";

    [NonSerialized] private byte[] cells;
    [NonSerialized] private bool decoded;
    [NonSerialized] private Texture2D texture;
    [NonSerialized] private Color32[] pixels;
    [NonSerialized] private bool textureDirty = true;
    [NonSerialized] private SpriteRenderer spriteRenderer;

    public int Width => width;
    public int Height => height;

    /// <summary>True once anything has been painted. Erasing everything makes it false again.</summary>
    public bool IsPainted => width > 0 && height > 0 && !string.IsNullOrEmpty(encodedCells);

    public SpriteRenderer SpriteRenderer =>
        spriteRenderer != null ? spriteRenderer : spriteRenderer = GetComponent<SpriteRenderer>();

    /// <summary>The sprite's rect in the piece's local units, before flipping. Zero with no sprite.</summary>
    public Rect LocalRect
    {
        get
        {
            Sprite sprite = SpriteRenderer.sprite;
            if (sprite == null) return Rect.zero;
            float ppu = sprite.pixelsPerUnit;
            return new Rect(-sprite.pivot / ppu, sprite.rect.size / ppu);
        }
    }

    /// <summary>Coverage as a texture: (c, c, c, c) per cell, bilinear, clamped. Black when unpainted.</summary>
    public Texture2D Texture
    {
        get
        {
            if (!IsPainted) return Texture2D.blackTexture;
            RefreshTexture();
            return texture;
        }
    }

    /// <summary>Coverage at a mask UV, 0..1, bilinear. 0 outside the mask or when unpainted.</summary>
    public float Sample(Vector2 uv)
    {
        if (!IsPainted || uv.x < 0f || uv.x > 1f || uv.y < 0f || uv.y > 1f) return 0f;
        Decode();
        return SampleGrid(cells, width, height, uv) / 255f;
    }

    /// <summary>Coverage at a world point, 0..1. 0 off the sprite's rect or when unpainted.</summary>
    public float SampleWorld(Vector2 worldPoint) => Sample(WorldToUV(worldPoint));

    /// <summary>
    /// A world point as a mask UV, following position, rotation, scale, parents, and the renderer's
    /// flips. Outside 0..1 when the point is off the sprite's rect (or there's no sprite).
    /// </summary>
    public Vector2 WorldToUV(Vector2 worldPoint)
    {
        Rect rect = LocalRect;
        if (rect.width <= 0f || rect.height <= 0f) return new Vector2(-1f, -1f);

        // Sprites flip their vertices around the pivot, which is the local origin.
        Vector3 local = transform.InverseTransformPoint(worldPoint);
        if (SpriteRenderer.flipX) local.x = -local.x;
        if (SpriteRenderer.flipY) local.y = -local.y;

        return new Vector2((local.x - rect.xMin) / rect.width, (local.y - rect.yMin) / rect.height);
    }

    public byte GetCell(int x, int y)
    {
        if (!IsPainted) return 0;
        Decode();
        return cells[y * width + x];
    }

    /// <summary>Writes one cell. Call <see cref="Allocate"/> first and <see cref="Commit"/> after.</summary>
    public void SetCell(int x, int y, byte value) => cells[y * width + x] = value;

    /// <summary>Makes sure the grid exists, sized from the sprite. Returns false if there's no sprite.</summary>
    public bool Allocate()
    {
        Decode();
        if (cells != null) return true;

        Vector2Int size = TargetSize();
        if (size.x == 0) return false;
        width = size.x;
        height = size.y;
        cells = new byte[width * height];
        return true;
    }

    /// <summary>Saves the cells after painting. An all-zero grid is dropped, so it costs nothing.</summary>
    public void Commit()
    {
        if (cells == null) return;
        encodedCells = Encode(cells);
        if (encodedCells.Length == 0)
        {
            cells = null;
            width = height = 0;
        }
        textureDirty = true;
    }

    public void Clear()
    {
        cells = null;
        decoded = true;
        width = height = 0;
        encodedCells = "";
        textureDirty = true;
    }

    private void OnValidate()
    {
        // Runs after undo/redo and inspector edits: drop the decoded copy and re-read the string.
        decoded = false;
        textureDirty = true;
        if (!IsPainted) return;

        Vector2Int size = TargetSize();
        if (size.x == 0 || (size.x == width && size.y == height)) return;

        // Resolution changed: resample the painted moss onto the new grid.
        Decode();
        var resized = new byte[size.x * size.y];
        for (int y = 0; y < size.y; y++)
        for (int x = 0; x < size.x; x++)
        {
            var uv = new Vector2((x + 0.5f) / size.x, (y + 0.5f) / size.y);
            resized[y * size.x + x] = (byte)Mathf.RoundToInt(SampleGrid(cells, width, height, uv));
        }
        width = size.x;
        height = size.y;
        cells = resized;
        Commit();
    }

    private void OnDestroy()
    {
        if (texture == null) return;
        if (Application.isPlaying) Destroy(texture);
        else DestroyImmediate(texture);
    }

    private Vector2Int TargetSize()
    {
        Sprite sprite = SpriteRenderer.sprite;
        if (sprite == null) return Vector2Int.zero;
        return new Vector2Int(
            Mathf.Max(1, Mathf.CeilToInt(sprite.rect.width / spritePixelsPerCell)),
            Mathf.Max(1, Mathf.CeilToInt(sprite.rect.height / spritePixelsPerCell)));
    }

    private void Decode()
    {
        if (decoded) return;
        decoded = true;
        cells = IsPainted ? DecodeRuns(encodedCells, width * height) : null;
        if (cells == null && IsPainted)
        {
            Debug.LogWarning($"MossMask on {name}: saved cells didn't match a {width}x{height} grid, cleared.", this);
            width = height = 0;
            encodedCells = "";
        }
    }

    private void RefreshTexture()
    {
        if (texture != null && (texture.width != width || texture.height != height))
        {
            if (Application.isPlaying) Destroy(texture);
            else DestroyImmediate(texture);
            texture = null;
        }
        if (texture == null)
        {
            texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
            {
                name = $"Moss Mask ({name})",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            textureDirty = true;
        }
        if (!textureDirty) return;

        Decode();
        if (pixels == null || pixels.Length != cells.Length) pixels = new Color32[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            byte c = cells[i];
            pixels[i] = new Color32(c, c, c, c);
        }
        texture.SetPixels32(pixels);
        texture.Apply(false);
        textureDirty = false;
    }

    private static float SampleGrid(byte[] grid, int w, int h, Vector2 uv)
    {
        float fx = Mathf.Clamp(uv.x * w - 0.5f, 0f, w - 1);
        float fy = Mathf.Clamp(uv.y * h - 0.5f, 0f, h - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Mathf.Min(x0 + 1, w - 1), y1 = Mathf.Min(y0 + 1, h - 1);
        float tx = fx - x0, ty = fy - y0;
        float bottom = Mathf.Lerp(grid[y0 * w + x0], grid[y0 * w + x1], tx);
        float top = Mathf.Lerp(grid[y1 * w + x0], grid[y1 * w + x1], tx);
        return Mathf.Lerp(bottom, top, ty);
    }

    // Run-length encoding: (count 1..255, value) pairs, then base64. Empty string when all zero.
    private static string Encode(byte[] data)
    {
        bool any = false;
        foreach (byte b in data)
            if (b != 0) { any = true; break; }
        if (!any) return "";

        var runs = new System.Collections.Generic.List<byte>(256);
        int i = 0;
        while (i < data.Length)
        {
            byte value = data[i];
            int count = 1;
            while (i + count < data.Length && data[i + count] == value && count < 255) count++;
            runs.Add((byte)count);
            runs.Add(value);
            i += count;
        }
        return Convert.ToBase64String(runs.ToArray());
    }

    private static byte[] DecodeRuns(string encoded, int length)
    {
        byte[] runs;
        try { runs = Convert.FromBase64String(encoded); }
        catch (FormatException) { return null; }

        var data = new byte[length];
        int at = 0;
        for (int r = 0; r + 1 < runs.Length; r += 2)
        {
            int count = runs[r];
            if (at + count > length) return null;
            for (int k = 0; k < count; k++) data[at++] = runs[r + 1];
        }
        return at == length ? data : null;
    }
}
