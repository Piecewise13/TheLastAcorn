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

    /// <summary>Stamps from the last mouse position to this one, spaced a quarter brush apart.</summary>
    private void StrokeTo(Vector2 mouse, float radius, bool erase)
    {
        Vector3 from = CursorWorld(lastMouse);
        Vector3 to = CursorWorld(mouse);
        float spacing = Mathf.Max(radius * 0.25f, 0.0001f);
        int steps = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(from, to) / spacing), 1, 200);
        for (int i = 1; i <= steps; i++)
            StampAt(Vector2.Lerp(lastMouse, mouse, i / (float)steps), radius, erase);
        lastMouse = mouse;
    }

    private void StampAt(Vector2 mouse, float radius, bool erase)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mouse);
        foreach (MossMask mask in masks)
            if (mask != null && mask.isActiveAndEnabled)
                Stamp(mask, ray, radius, MossBrushSettings.Strength, MossBrushSettings.Hardness, erase);
    }

    private static void Stamp(MossMask mask, Ray ray, float radius, float strength, float hardness, bool erase)
    {
        Rect rect = mask.LocalRect;
        if (rect.width <= 0f || rect.height <= 0f) return;
        if (erase && !mask.IsPainted) return;

        Transform t = mask.transform;
        if (!new Plane(t.forward, t.position).Raycast(ray, out float hit)) return;
        Vector3 center = ray.GetPoint(hit);

        // The circle's bounding square, mapped into mask UV, gives the cells worth checking.
        Matrix4x4 spriteToWorld = SpriteToWorld(mask);
        Matrix4x4 worldToSprite = spriteToWorld.inverse;
        Vector3 right = t.right.normalized * radius, up = t.up.normalized * radius;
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

        bool changed = false;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            float d = Vector3.Distance(origin + stepX * x + stepY * y, center) / radius;
            if (d >= 1f) continue;
            float falloff = d <= hardness ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - hardness) / (1f - hardness));
            float amount = strength * falloff;

            byte before = mask.GetCell(x, y);
            float after = erase ? before * (1f - amount) : before + (255f - before) * amount;
            byte value = (byte)Mathf.Clamp(erase ? Mathf.FloorToInt(after) : Mathf.CeilToInt(after), 0, 255);
            if (value == before) continue;
            mask.SetCell(x, y, value);
            changed = true;
        }

        mask.Commit();
        if (changed && PrefabUtility.IsPartOfPrefabInstance(mask))
            PrefabUtility.RecordPrefabInstancePropertyModifications(mask);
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

/// <summary>Brush settings, kept between sessions in EditorPrefs.</summary>
internal static class MossBrushSettings
{
    public static event Action Changed;
    public static int MaskCount;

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
