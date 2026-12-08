using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Scene-view brush that paints moss onto every <see cref="MossMask"/> under the cursor.
/// Left-drag paints, Shift+left-drag erases, [ and ] change the size, Alt+drag still pans.
/// One stroke is one undo step. While the tool is active, painted moss is previewed in green.
/// </summary>
[EditorTool("Moss Brush")]
public class MossBrushTool : EditorTool
{
    private static readonly int ControlHint = "MossBrushTool".GetHashCode();
    private static readonly Color PaintColor = new Color(0.45f, 0.95f, 0.35f, 1f);
    private static readonly Color EraseColor = new Color(1f, 0.4f, 0.35f, 1f);
    private static readonly Color PreviewTint = new Color(0.3f, 0.9f, 0.25f, 0.7f);

    private readonly List<MossMask> masks = new List<MossMask>();
    private bool masksStale = true;
    private Vector2 lastMouse;
    private Material previewMaterial;
    private GUIContent icon;

    public override GUIContent toolbarIcon =>
        icon ??= new GUIContent(EditorGUIUtility.IconContent("Grid.PaintTool").image, "Moss Brush");

    [MenuItem("Tools/The Last Acorn/Moss Brush")]
    private static void Activate() => ToolManager.SetActiveTool<MossBrushTool>();

    public override void OnActivated()
    {
        masksStale = true;
        EditorApplication.hierarchyChanged += MarkStale;
        Undo.undoRedoPerformed += OnUndoRedo;
    }

    public override void OnWillBeDeactivated()
    {
        EditorApplication.hierarchyChanged -= MarkStale;
        Undo.undoRedoPerformed -= OnUndoRedo;
        if (previewMaterial != null) DestroyImmediate(previewMaterial);
    }

    private void MarkStale() => masksStale = true;

    private void OnUndoRedo()
    {
        masksStale = true;
        SceneView.RepaintAll();
    }

    public override void OnToolGUI(EditorWindow window)
    {
        if (window is not SceneView view) return;
        Event e = Event.current;
        int id = GUIUtility.GetControlID(ControlHint, FocusType.Passive);

        if (masksStale) RefreshMasks();
        if (e.type == EventType.Repaint) DrawPreviews();
        if (e.alt) return; // leave Alt+drag to the scene view

        float radius = MossBrushSettings.Size * 0.5f;
        bool erase = e.shift;

        switch (e.GetTypeForControl(id))
        {
            case EventType.Layout:
                HandleUtility.AddDefaultControl(id);
                break;

            case EventType.MouseDown when e.button == 0:
                GUIUtility.hotControl = id;
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName(erase ? "Erase Moss" : "Paint Moss");
                rng = new System.Random(Environment.TickCount);
                strokeCarry = 0f;
                StampAt(e.mousePosition, radius, erase);
                lastMouse = e.mousePosition;
                e.Use();
                break;

            case EventType.MouseDrag when GUIUtility.hotControl == id:
                StrokeTo(e.mousePosition, radius, erase);
                e.Use();
                break;

            case EventType.MouseUp when GUIUtility.hotControl == id && e.button == 0:
                GUIUtility.hotControl = 0;
                Undo.CollapseUndoOperations(Undo.GetCurrentGroup());
                e.Use();
                break;

            case EventType.MouseMove:
                view.Repaint();
                break;

            case EventType.KeyDown when e.keyCode == KeyCode.LeftBracket || e.keyCode == KeyCode.RightBracket:
                MossBrushSettings.Size *= e.keyCode == KeyCode.RightBracket ? 1.15f : 1f / 1.15f;
                e.Use();
                view.Repaint();
                break;

            case EventType.Repaint:
                DrawCursor(e.mousePosition, radius, erase);
                break;
        }
    }

    private void RefreshMasks()
    {
        masks.Clear();
        masks.AddRange(FindObjectsByType<MossMask>(FindObjectsInactive.Exclude));
        masksStale = false;
        MossBrushSettings.MaskCount = masks.Count;
    }

    // ---- Painting -------------------------------------------------------------------------------

    /// <summary>
    /// One brush placement. In Mossy mode every dab gets its own rotation, size, scatter and noise
    /// seed, so the tip is a fresh moss blot each time instead of a fixed pattern showing through.
    /// </summary>
    private struct Dab
    {
        public Vector2 Offset;   // scatter, in brush radii along the mask's right/up
        public float Size;       // radius multiplier
        public float Cos, Sin;   // tip rotation
        public Vector2 Seed;     // where in noise space this tip is cut from
        public int GrainSeed;
    }

    private System.Random rng = new System.Random();

    /// <summary>Stamps from the last mouse position to this one, one dab every Spacing.</summary>
    private void StrokeTo(Vector2 mouse, float radius, bool erase)
    {
        Vector3 from = CursorWorld(lastMouse);
        Vector3 to = CursorWorld(mouse);
        float spacing = MossBrushSettings.Shape == MossBrushShape.Mossy
            ? radius * 2f * MossBrushSettings.Spacing
            : radius * 0.25f;
        spacing = Mathf.Max(spacing, 0.0001f);

        // Carry the leftover distance between events so dabs stay evenly spaced along the stroke.
        float dist = Vector3.Distance(from, to);
        if (strokeCarry + dist < spacing) { strokeCarry += dist; lastMouse = mouse; return; }
        int stamped = 0;
        for (float s = spacing - strokeCarry; s <= dist && stamped < 200; s += spacing, stamped++)
            StampAt(Vector2.Lerp(lastMouse, mouse, s / dist), radius, erase);
        strokeCarry = (strokeCarry + dist) % spacing;
        lastMouse = mouse;
    }

    private float strokeCarry;

    private void StampAt(Vector2 mouse, float radius, bool erase)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
        Dab dab = NextDab();
        foreach (MossMask mask in masks)
            if (mask != null && mask.isActiveAndEnabled)
                Stamp(mask, ray, radius, MossBrushSettings.Strength, MossBrushSettings.Hardness, erase, dab);
    }

    private Dab NextDab()
    {
        var dab = new Dab { Size = 1f, Cos = 1f };
        if (MossBrushSettings.Shape != MossBrushShape.Mossy) return dab;

        float R() => (float)rng.NextDouble();
        float angle = R() * Mathf.PI * 2f;
        float scatterAngle = R() * Mathf.PI * 2f, scatter = Mathf.Sqrt(R()) * MossBrushSettings.Scatter;
        dab.Offset = new Vector2(Mathf.Cos(scatterAngle), Mathf.Sin(scatterAngle)) * scatter;
        dab.Size = 1f + (R() * 2f - 1f) * MossBrushSettings.SizeJitter;
        dab.Cos = Mathf.Cos(angle);
        dab.Sin = Mathf.Sin(angle);
        dab.Seed = new Vector2(R() * 1000f, R() * 1000f);
        dab.GrainSeed = rng.Next();
        return dab;
    }

    private static void Stamp(MossMask mask, Ray ray, float radius, float strength, float hardness, bool erase, Dab dab)
    {
        Rect rect = mask.LocalRect;
        if (rect.width <= 0f || rect.height <= 0f) return;
        if (erase && !mask.IsPainted) return;

        Transform t = mask.transform;
        if (!new Plane(t.forward, t.position).Raycast(ray, out float hit)) return;
        Vector3 axisX = t.right.normalized, axisY = t.up.normalized;
        Vector3 center = ray.GetPoint(hit) + (axisX * dab.Offset.x + axisY * dab.Offset.y) * radius;
        radius *= dab.Size;

        // The circle's bounding square, mapped into mask UV, gives the cells worth checking.
        Matrix4x4 spriteToWorld = SpriteToWorld(mask);
        Matrix4x4 worldToSprite = spriteToWorld.inverse;
        Vector3 right = axisX * radius, up = axisY * radius;
        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
        foreach (Vector3 corner in new[] { center - right - up, center + right - up, center - right + up, center + right + up })
        {
            Vector2 uv = SpriteToUV(worldToSprite.MultiplyPoint3x4(corner), rect);
            min = Vector2.Min(min, uv);
            max = Vector2.Max(max, uv);
        }
        if (max.x < 0f || max.y < 0f || min.x > 1f || min.y > 1f) return;

        Undo.RecordObject(mask, erase ? "Erase Moss" : "Paint Moss");
        if (!mask.Allocate()) return;

        int w = mask.Width, h = mask.Height;
        int x0 = Mathf.Clamp(Mathf.FloorToInt(min.x * w), 0, w - 1);
        int x1 = Mathf.Clamp(Mathf.CeilToInt(max.x * w), 0, w - 1);
        int y0 = Mathf.Clamp(Mathf.FloorToInt(min.y * h), 0, h - 1);
        int y1 = Mathf.Clamp(Mathf.CeilToInt(max.y * h), 0, h - 1);

        // Cell centres are affine in (x, y), so step across the grid instead of transforming each one.
        Vector3 origin = UVToWorld(spriteToWorld, rect, new Vector2(0.5f / w, 0.5f / h));
        Vector3 stepX = UVToWorld(spriteToWorld, rect, new Vector2(1.5f / w, 0.5f / h)) - origin;
        Vector3 stepY = UVToWorld(spriteToWorld, rect, new Vector2(0.5f / w, 1.5f / h)) - origin;

        bool mossy = MossBrushSettings.Shape == MossBrushShape.Mossy;
        // Clump size and grain are in world units; convert them to brush radii for the tip.
        float clumpsPerRadius = radius / MossBrushSettings.PatternScale;
        float grainPerRadius = radius / (MossBrushSettings.PatternScale * 0.025f);
        float grain = MossBrushSettings.Grain;

        bool changed = false;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            Vector3 offset = origin + stepX * x + stepY * y - center;
            float tip = 1f;
            float d;
            if (mossy)
            {
                // Brush-local coordinates, rotated by this dab's angle.
                float lx = Vector3.Dot(offset, axisX) / radius, ly = Vector3.Dot(offset, axisY) / radius;
                float u = lx * dab.Cos - ly * dab.Sin, v = lx * dab.Sin + ly * dab.Cos;
                d = Mathf.Sqrt(u * u + v * v);
                tip = MossTip(u, v, ref d, dab, clumpsPerRadius, grainPerRadius, grain);
            }
            else d = offset.magnitude / radius;
            if (d >= 1f || tip <= 0f) continue;

            float falloff = d <= hardness ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - hardness) / (1f - hardness));
            float amount = strength * falloff;

            byte before = mask.GetCell(x, y);
            float after;
            if (erase) after = before * (1f - amount * tip);
            else
            {
                // Each dab raises a cell toward its own tip value, so one dab leaves its texture
                // behind; overlapping dabs (different tips) fill in gradually, like in Photoshop.
                float target = 255f * tip;
                if (before >= target) continue;
                after = before + (target - before) * amount;
            }
            byte value = (byte)Mathf.Clamp(erase ? Mathf.FloorToInt(after) : Mathf.CeilToInt(after), 0, 255);
            if (value == before) continue;
            mask.SetCell(x, y, value);
            changed = true;
        }

        mask.Commit();
        if (changed && PrefabUtility.IsPartOfPrefabInstance(mask))
            PrefabUtility.RecordPrefabInstancePropertyModifications(mask);
    }

    // ---- Mossy tip ------------------------------------------------------------------------------

    /// <summary>
    /// The moss tip at brush-local (u, v), radius 1: clumps with thin gaps, speckle, and a ragged rim
    /// (it pushes <paramref name="d"/> in and out). Every dab samples a different patch of noise.
    /// </summary>
    private static float MossTip(float u, float v, ref float d, Dab dab, float clumpsPerRadius, float grainPerRadius, float grain)
    {
        d += (Fbm(u * clumpsPerRadius * 3f + dab.Seed.y, v * clumpsPerRadius * 3f - dab.Seed.x) - 0.5f) * 0.7f;

        float clump = Fbm(u * clumpsPerRadius + dab.Seed.x, v * clumpsPerRadius + dab.Seed.y);
        float coverage = Mathf.Lerp(0.15f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.62f, clump)));

        float speck = Hash(Mathf.FloorToInt(u * grainPerRadius) ^ dab.GrainSeed, Mathf.FloorToInt(v * grainPerRadius));
        return coverage * Mathf.Lerp(1f, Mathf.Sqrt(speck), grain);
    }

    /// <summary>Three octaves of Perlin noise, roughly 0–1.</summary>
    private static float Fbm(float x, float y)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        for (int i = 0; i < 3; i++)
        {
            sum += Mathf.PerlinNoise(x + 113.1f * i, y - 57.9f * i) * amp;
            norm += amp;
            x *= 2.03f; y *= 2.03f; amp *= 0.5f;
        }
        return sum / norm;
    }

    private static float Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215f;
        }
    }

    /// <summary>Sprite space (the sprite's rect, unflipped) to world, including the renderer's flips.</summary>
    private static Matrix4x4 SpriteToWorld(MossMask mask)
    {
        SpriteRenderer sr = mask.SpriteRenderer;
        Vector3 flip = new Vector3(sr.flipX ? -1f : 1f, sr.flipY ? -1f : 1f, 1f);
        return mask.transform.localToWorldMatrix * Matrix4x4.Scale(flip);
    }

    private static Vector2 SpriteToUV(Vector3 sprite, Rect rect) =>
        new Vector2((sprite.x - rect.xMin) / rect.width, (sprite.y - rect.yMin) / rect.height);

    private static Vector3 UVToWorld(Matrix4x4 spriteToWorld, Rect rect, Vector2 uv) =>
        spriteToWorld.MultiplyPoint3x4(new Vector3(rect.xMin + uv.x * rect.width, rect.yMin + uv.y * rect.height, 0f));

    // ---- Drawing --------------------------------------------------------------------------------

    private static Vector3 CursorWorld(Vector2 mouse)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
        return new Plane(Vector3.forward, Vector3.zero).Raycast(ray, out float hit) ? ray.GetPoint(hit) : ray.origin;
    }

    private static void DrawCursor(Vector2 mouse, float radius, bool erase)
    {
        Vector3 center = CursorWorld(mouse);
        Color color = erase ? EraseColor : PaintColor;
        Handles.color = color;
        Handles.DrawWireDisc(center, Vector3.forward, radius, 2f);
        if (MossBrushSettings.Hardness < 0.99f)
        {
            Handles.color = new Color(color.r, color.g, color.b, 0.4f);
            Handles.DrawWireDisc(center, Vector3.forward, radius * MossBrushSettings.Hardness);
        }
    }

    /// <summary>Draws each painted mask as a green layer over its sprite rect.</summary>
    private void DrawPreviews()
    {
        if (previewMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            if (shader == null) return;
            previewMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        previewMaterial.color = PreviewTint;

        foreach (MossMask mask in masks)
        {
            if (mask == null || !mask.isActiveAndEnabled || !mask.IsPainted) continue;
            Rect rect = mask.LocalRect;
            previewMaterial.mainTexture = mask.Texture;
            previewMaterial.SetPass(0);

            GL.PushMatrix();
            GL.MultMatrix(Handles.matrix * SpriteToWorld(mask));
            GL.Begin(GL.QUADS);
            GL.Color(Color.white);
            GL.TexCoord2(0f, 0f); GL.Vertex3(rect.xMin, rect.yMin, 0f);
            GL.TexCoord2(0f, 1f); GL.Vertex3(rect.xMin, rect.yMax, 0f);
            GL.TexCoord2(1f, 1f); GL.Vertex3(rect.xMax, rect.yMax, 0f);
            GL.TexCoord2(1f, 0f); GL.Vertex3(rect.xMax, rect.yMin, 0f);
            GL.End();
            GL.PopMatrix();
        }
    }
}

internal enum MossBrushShape { Soft, Mossy }

/// <summary>Brush settings, kept between sessions in EditorPrefs.</summary>
internal static class MossBrushSettings
{
    public static event Action Changed;
    public static int MaskCount;

    public static MossBrushShape Shape
    {
        get => (MossBrushShape)EditorPrefs.GetInt("TLA.MossBrush.Shape", (int)MossBrushShape.Mossy);
        set { EditorPrefs.SetInt("TLA.MossBrush.Shape", (int)value); Changed?.Invoke(); }
    }

    /// <summary>World size of one moss clump.</summary>
    public static float PatternScale
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.PatternScale", 0.6f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.PatternScale", Mathf.Clamp(value, 0.05f, 10f)); Changed?.Invoke(); }
    }

    /// <summary>Gap between dabs, as a fraction of the brush diameter.</summary>
    public static float Spacing
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.Spacing", 0.3f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.Spacing", Mathf.Clamp(value, 0.02f, 2f)); Changed?.Invoke(); }
    }

    /// <summary>How far each dab can land from the cursor, in brush radii.</summary>
    public static float Scatter
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.Scatter", 0.35f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.Scatter", Mathf.Clamp(value, 0f, 2f)); Changed?.Invoke(); }
    }

    /// <summary>Random size change per dab, 0 = none, 0.5 = between half and one and a half.</summary>
    public static float SizeJitter
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.SizeJitter", 0.3f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.SizeJitter", Mathf.Clamp(value, 0f, 0.9f)); Changed?.Invoke(); }
    }

    /// <summary>0 = smooth clumps, 1 = heavy speckle.</summary>
    public static float Grain
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.Grain", 0.6f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.Grain", Mathf.Clamp01(value)); Changed?.Invoke(); }
    }

    public static float Size
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.Size", 1f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.Size", Mathf.Clamp(value, 0.05f, 20f)); Changed?.Invoke(); }
    }

    public static float Strength
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.Strength", 0.6f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.Strength", Mathf.Clamp01(value)); Changed?.Invoke(); }
    }

    public static float Hardness
    {
        get => EditorPrefs.GetFloat("TLA.MossBrush.Hardness", 0.5f);
        set { EditorPrefs.SetFloat("TLA.MossBrush.Hardness", Mathf.Clamp(value, 0f, 0.99f)); Changed?.Invoke(); }
    }
}

/// <summary>The brush's settings panel, shown in the Scene view while the Moss Brush is active.</summary>
[Overlay(typeof(SceneView), "tla-moss-brush", "Moss Brush")]
internal class MossBrushOverlay : Overlay, ITransientOverlay
{
    public bool visible => ToolManager.activeToolType == typeof(MossBrushTool);

    public override VisualElement CreatePanelContent()
    {
        var root = new VisualElement { style = { minWidth = 240, paddingLeft = 4, paddingRight = 4 } };

        Slider size = AddSlider(root, "Size", 0.05f, 10f, MossBrushSettings.Size, v => MossBrushSettings.Size = v);
        AddSlider(root, "Strength", 0.05f, 1f, MossBrushSettings.Strength, v => MossBrushSettings.Strength = v);
        AddSlider(root, "Hardness", 0f, 0.99f, MossBrushSettings.Hardness, v => MossBrushSettings.Hardness = v);

        var shape = new EnumField("Shape", MossBrushSettings.Shape);
        shape.RegisterValueChangedCallback(e => MossBrushSettings.Shape = (MossBrushShape)e.newValue);
        root.Add(shape);
        var mossyOptions = new VisualElement();
        AddSlider(mossyOptions, "Clump Size", 0.05f, 5f, MossBrushSettings.PatternScale, v => MossBrushSettings.PatternScale = v);
        AddSlider(mossyOptions, "Grain", 0f, 1f, MossBrushSettings.Grain, v => MossBrushSettings.Grain = v);
        AddSlider(mossyOptions, "Spacing", 0.02f, 2f, MossBrushSettings.Spacing, v => MossBrushSettings.Spacing = v);
        AddSlider(mossyOptions, "Scatter", 0f, 2f, MossBrushSettings.Scatter, v => MossBrushSettings.Scatter = v);
        AddSlider(mossyOptions, "Size Jitter", 0f, 0.9f, MossBrushSettings.SizeJitter, v => MossBrushSettings.SizeJitter = v);
        root.Add(mossyOptions);

        var count = new Label();
        var help = new Label("Drag to paint · Shift+drag to erase · [ ] size")
        {
            style = { opacity = 0.7f, marginTop = 4, whiteSpace = WhiteSpace.Normal },
        };
        var add = new Button(AddMasksToSelection) { text = "Add Moss Mask to Selection" };
        root.Add(help);
        root.Add(add);
        root.Add(count);

        void Sync()
        {
            size.SetValueWithoutNotify(MossBrushSettings.Size);
            mossyOptions.style.display = MossBrushSettings.Shape == MossBrushShape.Mossy ? DisplayStyle.Flex : DisplayStyle.None;
            count.text = MossBrushSettings.MaskCount == 0
                ? "No Moss Masks in the scene yet. Select trunk pieces and add one."
                : $"{MossBrushSettings.MaskCount} Moss Mask(s) in the scene";
        }
        Sync();
        MossBrushSettings.Changed += Sync;
        root.RegisterCallback<DetachFromPanelEvent>(_ => MossBrushSettings.Changed -= Sync);
        root.schedule.Execute(Sync).Every(500);
        return root;
    }

    private static Slider AddSlider(VisualElement root, string label, float low, float high, float value, Action<float> set)
    {
        var slider = new Slider(label, low, high) { value = value, showInputField = true };
        slider.RegisterValueChangedCallback(e => set(e.newValue));
        root.Add(slider);
        return slider;
    }

    private static void AddMasksToSelection()
    {
        int added = 0;
        foreach (GameObject go in Selection.gameObjects)
        {
            if (go.GetComponent<SpriteRenderer>() == null || go.GetComponent<MossMask>() != null) continue;
            Undo.AddComponent<MossMask>(go);
            added++;
        }
        if (added == 0)
            Debug.Log("Moss Brush: select GameObjects with a Sprite Renderer (trunk pieces) that don't have a Moss Mask yet.");
    }
}
