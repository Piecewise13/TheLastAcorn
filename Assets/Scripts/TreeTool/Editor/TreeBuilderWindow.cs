using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Scene-view tool that builds a tree from paths you click out. The trunk path starts where you first click and
/// gets a point per click; clicking on any path's line starts a branch path there. Paths stay on screen and their
/// points can be dragged. After every change the open tree is rebuilt from the paths: a base at the trunk's first
/// point, then pieces chained along each path, a fork fitted wherever a branch leaves its parent, and a cap with
/// leaf clumps at every tip. Below the first Y-fork pieces come from Trunks; above it, on both arms, from Limbs.
/// Pieces are snapped by matching two-point sockets, picked so their seam widths match (so narrow pieces follow
/// narrow seams), sized so the fewest pieces cover each stretch, and bent up to Max Bend Per Piece to follow the
/// path. A path's last node marks where its leaves go.
/// <para>
/// The paths and settings live on the tree itself (<see cref="TreePaths"/> on its root), so any tree built here
/// can be reopened later by clicking its paths with Draw on, or by selecting it.
/// </para>
/// </summary>
public class TreeBuilderWindow : EditorWindow
{
    /// <summary>Where a chain has got to: the seam the next piece goes on and how far along its path it is.</summary>
    private struct GrowState
    {
        public Vector3 seamA;
        public Vector3 seamB;
        public float progress;
        public float placedLength;
        public float window;
    }

    /// <summary>One prefab tried at the current seam: where it would sit and how far it would need to turn.</summary>
    private struct Candidate
    {
        public GameObject prefab;
        public TreePiece data;
        public PiecePose pose;
        public Vector3 pivot;
        public float span;
        public float turn;
        public bool isFork;
        public bool isCrooked;
    }

    /// <summary>A branch path that has to fork off the path being grown.</summary>
    private struct Attachment
    {
        public int child;
        public float distance;
        public Vector3 target;
        public Vector2 childDirection;
    }

    private enum HoverKind
    {
        None,
        Point,
        Line,
        OtherTree
    }

    [Header("New trees")]
    [Tooltip("Settings a new tree starts with. An open tree uses and edits its own copy, stored on the tree.")]
    [SerializeField] private TreeBuildSettings defaults = new TreeBuildSettings();

    [Header("State")]
    [SerializeField] private bool drawing;
    [SerializeField] private GameObject openTreeRoot;
    [SerializeField] private int activePath;

    // Transient scene state (not serialized).
    private TreePaths cachedData;
    private readonly List<TreePaths> sceneTrees = new List<TreePaths>();
    private TreePaths hoverTree;

    /// <summary>Pieces placed by the rebuild in progress; written to the tree in one recorded step at the end.</summary>
    private readonly List<GameObject> building = new List<GameObject>();
    private HoverKind hoverKind;
    private int hoverPath = -1;
    private int hoverPoint = -1;
    private int hoverSegment;
    private float hoverT;
    private Vector3 hoverWorld;
    private int dragPath = -1;
    private int dragPoint = -1;
    private int dragGroup;
    private bool dragMoved;
    private Vector2 pressMouse;
    private int sceneControlId;

    private const int MaxPiecesPerChain = 60;
    private const float MinPieceScale = 0.15f;

    /// <summary>Most plain pieces tried before the fork when fitting a fork to a branch start.</summary>
    private const int MaxFillPieces = 3;

    /// <summary>Score added to a fork whose spare arm is on the other side from the branch.</summary>
    private const float WrongSidePenalty = 1000f;

    /// <summary>Fork score per unit of |ln scale|, so forks that fit the seam's width win close calls.</summary>
    private const float ForkWidthWeight = 4f;

    /// <summary>
    /// Pieces whose |ln scale| is within this of the best-fitting piece count as a width match (about 16%).
    /// Keeps fat trunk art off thin seams so the tree tapers through the narrower pieces instead of squashing.
    /// </summary>
    private const float WidthTolerance = 0.15f;

    /// <summary>A piece whose Out seam turns more than this from its In seam, in degrees, counts as crooked.</summary>
    private const float CrookedPieceAngle = 12f;

    /// <summary>
    /// A fork whose continuing arm is narrower than this fraction of its In seam is a Y-fork: everything above it,
    /// on both arms, grows from Limbs. A side-branch fork that keeps the trunk's width leaves it on Trunks.
    /// </summary>
    private const float YForkWidthRatio = 0.85f;

    /// <summary>Fork-fit score per filler piece, in seam widths, so one long piece beats several short ones.</summary>
    private const float FillerPenalty = 0.5f;

    /// <summary>Pieces whose length is within this fraction of the longest piece of the ideal length count as a fit.</summary>
    private const float FillTolerance = 0.15f;

    /// <summary>How far up a cap its leaf clumps sit, as a fraction of the cap's height (hand-built trees: 60-70%).</summary>
    private const float LeafHeight = 0.67f;

    /// <summary>Sideways offsets of the leaf clumps on one cap, in clump widths, for 1, 2 and 3 clumps.</summary>
    private static readonly float[][] LeafSpread =
    {
        new[] { 0f },
        new[] { -0.23f, 0.14f },
        new[] { -0.3f, 0.05f, 0.28f }
    };

    /// <summary>
    /// World Z each piece moves toward the camera per unit of height above the tree's root, so where pieces overlap
    /// the one higher up the tree draws in front (sprites on the same sorting order sort by Z).
    /// </summary>
    private const float DepthPerUnit = 0.01f;

    /// <summary>With Override Sorting Order on, leaf clumps get this much above the base so they stay in front.</summary>
    private const int LeafSortingOffset = 1000;

    /// <summary>Path length that shares one set of random rolls, so a regrown limb keeps most of its pieces.</summary>
    private const float SeedBucket = 4f;

    private const float PointPickPixels = 9f;
    private const float LinePickPixels = 7f;

    private static readonly Color TrunkColor = new Color(0.3f, 1f, 0.3f);
    private static readonly Color BranchColor = new Color(1f, 0.55f, 0.1f);

    [MenuItem("Tools/The Last Acorn/Tree Builder")]
    public static void Open()
    {
        TreeBuilderWindow window = GetWindow<TreeBuilderWindow>("Tree Builder");
        window.minSize = new Vector2(280f, 300f);
        window.Show();
    }

    private void OnEnable()
    {
        SceneView.duringSceneGui += OnSceneGUI;
        Undo.undoRedoPerformed += OnUndoRedo;
        Selection.selectionChanged += OnSelectionChanged;
        EditorApplication.hierarchyChanged += RefreshSceneTrees;
        RefreshSceneTrees();
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        Undo.undoRedoPerformed -= OnUndoRedo;
        Selection.selectionChanged -= OnSelectionChanged;
        EditorApplication.hierarchyChanged -= RefreshSceneTrees;
    }

    private void RefreshSceneTrees()
    {
        sceneTrees.Clear();
        sceneTrees.AddRange(Object.FindObjectsByType<TreePaths>());
        SceneView.RepaintAll();
    }

    /// <summary>With Draw on, selecting a built tree (or any of its pieces) opens it for editing.</summary>
    private void OnSelectionChanged()
    {
        if (!drawing || Selection.activeGameObject == null)
            return;
        TreePaths tree = Selection.activeGameObject.GetComponentInParent<TreePaths>();
        if (tree != null && tree.gameObject != openTreeRoot)
            OpenTree(tree);
    }

    /// <summary>The open tree's stored paths and settings, or null when no tree is open.</summary>
    private TreePaths Data
    {
        get
        {
            if (openTreeRoot == null)
                return null;
            if (cachedData == null || cachedData.gameObject != openTreeRoot)
                cachedData = openTreeRoot.GetComponent<TreePaths>();
            return cachedData;
        }
    }

    private static readonly List<TreePath> NoPaths = new List<TreePath>();

    private List<TreePath> paths => Data != null ? Data.paths : NoPaths;

    /// <summary>Settings in use: the open tree's own, otherwise the ones a new tree will start with.</summary>
    private TreeBuildSettings S => Data != null ? Data.settings : defaults;

    private Vector3 ToWorld(Vector3 local) => openTreeRoot.transform.TransformPoint(local);

    private Vector3 ToLocal(Vector3 world)
    {
        Vector3 local = openTreeRoot.transform.InverseTransformPoint(world);
        local.z = 0f;
        return local;
    }

    private void OpenTree(TreePaths tree)
    {
        openTreeRoot = tree.gameObject;
        cachedData = tree;
        activePath = 0;
        hoverKind = HoverKind.None;
        Repaint();
        SceneView.RepaintAll();
    }

    private void OnUndoRedo()
    {
        activePath = Mathf.Clamp(activePath, 0, Mathf.Max(0, paths.Count - 1));
        Repaint();
        SceneView.RepaintAll();
    }

    private bool TreeOpen => Data != null && paths.Count > 0;

    // -------------------------------------------------------------------------
    // Window
    // -------------------------------------------------------------------------

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Tree Builder", EditorStyles.boldLabel);

        TreeBuildSettings s = S;
        if (Data != null)
            Undo.RecordObject(Data, "Change Tree Settings"); // no undo step unless something changes

        EditorGUI.BeginChangeCheck();
        s.library = (TreePieceLibrary)EditorGUILayout.ObjectField("Library", s.library, typeof(TreePieceLibrary), false);

        if (s.library == null || s.library.Species.Count == 0)
        {
            EditorGUI.EndChangeCheck();
            EditorGUILayout.HelpBox(
                "Assign a Tree Piece Library with at least one species. Create one via " +
                "Assets > Create > The Last Acorn > Tree Piece Library.",
                MessageType.Warning);
            drawing = false;
            return;
        }

        string[] names = s.library.GetSpeciesNames();
        s.speciesIndex = Mathf.Clamp(s.speciesIndex, 0, names.Length - 1);
        s.speciesIndex = EditorGUILayout.Popup("Species", s.speciesIndex, names);

        EditorGUILayout.Space();
        s.scaleToFit = EditorGUILayout.Toggle(
            new GUIContent("Scale To Fit", "Uniformly scale each piece so both connection points line up exactly."),
            s.scaleToFit);
        using (new EditorGUI.DisabledScope(!s.scaleToFit))
        {
            s.minThickness = Mathf.Max(0f, EditorGUILayout.FloatField(
                new GUIContent("Min Thickness", "Thinnest a piece may get: the width of its In seam, in world units. " +
                                                "Pieces on thinner seams are scaled up to this, so limbs still taper but " +
                                                "stop shrinking at the tips. 0 = no limit."),
                s.minThickness));
        }
        s.followPath = EditorGUILayout.Toggle(
            new GUIContent("Follow Path", "Bend pieces so the tree follows the path. Off: pieces stack straight " +
                                          "along their sockets and only the path's length is used."),
            s.followPath);
        using (new EditorGUI.DisabledScope(!s.followPath))
        {
            s.maxBendPerPiece = Mathf.Clamp(EditorGUILayout.FloatField(
                new GUIContent("Max Bend Per Piece", "Most a piece may be rotated at its joint to follow the path, in degrees."),
                s.maxBendPerPiece), 0f, 90f);
            s.varietyTolerance = Mathf.Max(0f, EditorGUILayout.FloatField(
                new GUIContent("Variety Tolerance", "Pieces whose natural lean is within this many degrees of the best " +
                                                    "fit are picked from at random. 0 always takes the best fit."),
                s.varietyTolerance));
            s.crookedAbove = EditorGUILayout.Slider(
                new GUIContent("Crooked Above", "Crooked pieces (ones that turn more than " +
                                                $"{CrookedPieceAngle:0}° between their sockets, like Split 1/2) are only used " +
                                                "where a straight piece would have to bend more than this many degrees to " +
                                                "follow the path, and never two in a row. Higher = straighter trees."),
                s.crookedAbove, 0f, 90f);
        }
        s.extraForkChance = EditorGUILayout.Slider(
            new GUIContent("Extra Fork Chance", "Chance a piece is a fork nobody branches from (leaves a bare arm). " +
                                                "Branches you add always get their own fork."),
            s.extraForkChance, 0f, 1f);

        EditorGUILayout.Space();
        s.overrideSortingOrder = EditorGUILayout.Toggle(
            new GUIContent("Override Sorting", "Assign an incrementing sprite sorting order to placed pieces."),
            s.overrideSortingOrder);
        using (new EditorGUI.DisabledScope(!s.overrideSortingOrder))
        {
            s.baseSortingOrder = EditorGUILayout.IntField("Base Sorting Order", s.baseSortingOrder);
        }

        // Settings feed the build, so show their effect on the open tree straight away, and let the next new
        // tree start from them too.
        if (EditorGUI.EndChangeCheck() && Data != null)
        {
            defaults = s.Clone();
            if (TreeOpen)
                RebuildWithUndo("Change Tree Settings", recordPaths: false);
        }

        EditorGUILayout.Space();
        bool newDrawing = GUILayout.Toggle(drawing, drawing ? "Drawing (click to stop)" : "Draw", "Button", GUILayout.Height(30f));
        if (newDrawing != drawing)
        {
            drawing = newDrawing;
            SceneView.RepaintAll();
        }

        EditorGUILayout.Space();
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(!TreeOpen))
            {
                if (GUILayout.Button("Done"))
                    CommitTree();
                if (GUILayout.Button("Reroll"))
                    Reroll();
                if (GUILayout.Button("Delete Tree"))
                    CancelTree();
            }
        }

        TreePaths selectedTree = Selection.activeGameObject != null
            ? Selection.activeGameObject.GetComponentInParent<TreePaths>()
            : null;
        using (new EditorGUI.DisabledScope(selectedTree == null || selectedTree.gameObject == openTreeRoot))
        {
            if (GUILayout.Button("Edit Selected Tree"))
            {
                OpenTree(selectedTree);
                drawing = true;
            }
        }

        EditorGUILayout.Space();
        if (TreeOpen)
            EditorGUILayout.HelpBox(
                $"Open tree: {openTreeRoot.name} ({paths.Count} path{(paths.Count == 1 ? "" : "s")}).\n" +
                "• Click empty space: add a point to the highlighted path.\n" +
                "• Click a node: start a branch from it. Click a path's last node: continue that path.\n" +
                "• Drag a node: move it. Click on a line: add a node there (then click it to branch).\n" +
                "• Backspace: remove the last point. Enter / Done: stop editing (the paths are kept on the tree).\n" +
                "Rebuilding replaces the tree's generated pieces, so hand edits to them are lost on the next change. " +
                "Move the tree by moving its root.",
                MessageType.Info);
        else
            EditorGUILayout.HelpBox(
                "Turn on Draw, then click empty space to place the base of a new tree. Built trees show their paths " +
                "faintly while drawing: click one (or select the tree) to edit it again.",
                MessageType.None);
    }

    // -------------------------------------------------------------------------
    // Scene interaction
    // -------------------------------------------------------------------------

    private void OnSceneGUI(SceneView sceneView)
    {
        if (!drawing || S.library == null)
            return;

        sceneControlId = GUIUtility.GetControlID(FocusType.Passive);
        HandleUtility.AddDefaultControl(sceneControlId);

        Event evt = Event.current;
        if (evt.type == EventType.MouseMove)
            sceneView.Repaint();

        if (dragPath < 0 && (evt.type == EventType.MouseMove || evt.type == EventType.MouseDown || evt.type == EventType.Repaint))
            UpdateHover(evt.mousePosition);

        if (evt.type == EventType.Repaint)
            DrawOverlay(evt.mousePosition);

        // Delete / Cmd+Backspace would delete the selected object; while a tree is open they remove a point.
        if (TreeOpen && (evt.type == EventType.ValidateCommand || evt.type == EventType.ExecuteCommand) &&
            (evt.commandName == "Delete" || evt.commandName == "SoftDelete"))
        {
            if (evt.type == EventType.ExecuteCommand)
                RemoveLastPoint();
            evt.Use();
            return;
        }

        // Keys arrive whoever has keyboard focus, so read them from the raw event type.
        if (evt.type == EventType.KeyDown)
        {
            HandleKeys(evt);
            return;
        }

        switch (evt.GetTypeForControl(sceneControlId))
        {
            case EventType.MouseDown when evt.button == 0 && !evt.alt:
                OnMouseDown(evt);
                break;
            case EventType.MouseDrag when evt.button == 0 && dragPath >= 0:
                // A press only becomes a move once the mouse travels a few pixels, so a click stays a click.
                if (!dragMoved && Vector2.Distance(evt.mousePosition, pressMouse) >= 4f)
                {
                    dragMoved = true;
                    dragGroup = BeginUndoGroup("Move Tree Point");
                    Undo.RecordObject(Data, "Move Tree Point");
                }
                if (dragMoved)
                {
                    paths[dragPath].points[dragPoint] = ToLocal(MouseToWorld(evt.mousePosition));
                    sceneView.Repaint();
                }
                evt.Use();
                break;
            case EventType.MouseUp when evt.button == 0 && dragPath >= 0:
                if (dragMoved)
                    FinishDrag();
                else
                    ClickNode();
                evt.Use();
                break;
        }
    }

    private void HandleKeys(Event evt)
    {
        if (!TreeOpen)
            return;

        if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
        {
            CommitTree();
            evt.Use();
        }
        else if (evt.keyCode == KeyCode.Escape)
        {
            CommitTree();
            evt.Use();
        }
        else if (evt.keyCode == KeyCode.Backspace || evt.keyCode == KeyCode.Delete)
        {
            RemoveLastPoint();
            evt.Use();
        }
    }

    private void OnMouseDown(Event evt)
    {
        Vector3 world = MouseToWorld(evt.mousePosition);

        if (hoverKind == HoverKind.OtherTree && hoverTree != null)
        {
            OpenTree(hoverTree);
        }
        else if (TreeOpen && hoverKind == HoverKind.Point)
        {
            // Decided on release: a drag moves the node, a click branches from it (or continues the path).
            dragPath = hoverPath;
            dragPoint = hoverPoint;
            dragMoved = false;
            pressMouse = evt.mousePosition;
            GUIUtility.hotControl = sceneControlId;
        }
        else if (TreeOpen && hoverKind == HoverKind.Line)
        {
            InsertPoint(hoverPath, hoverSegment, hoverT);
        }
        else
        {
            AddPoint(world);
        }

        evt.Use();
        Repaint();
    }

    /// <summary>
    /// A click on a node without dragging. The last node of a path makes that path the one clicks extend;
    /// any other node starts a branch from it.
    /// </summary>
    private void ClickNode()
    {
        int path = dragPath;
        int point = dragPoint;
        dragPath = -1;
        dragPoint = -1;
        GUIUtility.hotControl = 0;

        if (point == paths[path].points.Count - 1)
        {
            activePath = path;
        }
        else
        {
            // Index of the node in the path's polyline (a branch's polyline starts with its start on the parent).
            int polyIndex = paths[path].parent < 0 ? point : point + 1;
            StartBranch(path, polyIndex, 0f);
        }
        Repaint();
        SceneView.RepaintAll();
    }

    private void FinishDrag()
    {
        dragPath = -1;
        dragPoint = -1;
        GUIUtility.hotControl = 0;
        Rebuild();
        Undo.CollapseUndoOperations(dragGroup);
        Repaint();
    }

    /// <summary>Finds the point or path line under the mouse, in screen pixels. Points win over lines.</summary>
    private void UpdateHover(Vector2 mouse)
    {
        hoverKind = HoverKind.None;
        hoverPath = -1;
        hoverTree = null;
        if (!TreeOpen)
        {
            HoverOtherTrees(mouse);
            return;
        }

        float best = PointPickPixels;
        for (int i = 0; i < paths.Count; i++)
        {
            List<Vector3> points = paths[i].points;
            for (int j = 0; j < points.Count; j++)
            {
                float d = Vector2.Distance(mouse, HandleUtility.WorldToGUIPoint(ToWorld(points[j])));
                if (d <= best)
                {
                    best = d;
                    hoverKind = HoverKind.Point;
                    hoverPath = i;
                    hoverPoint = j;
                }
            }
        }
        if (hoverKind == HoverKind.Point)
            return;

        best = LinePickPixels;
        for (int i = 0; i < paths.Count; i++)
        {
            List<Vector3> poly = Polyline(i);
            for (int s = 0; s + 1 < poly.Count; s++)
            {
                Vector2 a = HandleUtility.WorldToGUIPoint(poly[s]);
                Vector2 ab = HandleUtility.WorldToGUIPoint(poly[s + 1]) - a;
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(mouse - a, ab) / ab.sqrMagnitude) : 0f;
                float d = Vector2.Distance(mouse, a + ab * t);
                if (d <= best)
                {
                    best = d;
                    hoverKind = HoverKind.Line;
                    hoverPath = i;
                    hoverSegment = s;
                    hoverT = t;
                    hoverWorld = Vector3.Lerp(poly[s], poly[s + 1], t);
                }
            }
        }

        if (hoverKind == HoverKind.None)
            HoverOtherTrees(mouse);
    }

    /// <summary>Finds another built tree whose path lines are under the mouse, so a click can open it.</summary>
    private void HoverOtherTrees(Vector2 mouse)
    {
        float best = LinePickPixels;
        foreach (TreePaths tree in sceneTrees)
        {
            if (tree == null || tree.gameObject == openTreeRoot)
                continue;
            for (int i = 0; i < tree.paths.Count; i++)
            {
                List<Vector3> poly = PolylineOf(tree, i);
                for (int s = 0; s < poly.Count; s++)
                {
                    Vector2 a = HandleUtility.WorldToGUIPoint(poly[s]);
                    Vector2 ab = s + 1 < poly.Count ? HandleUtility.WorldToGUIPoint(poly[s + 1]) - a : Vector2.zero;
                    float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(mouse - a, ab) / ab.sqrMagnitude) : 0f;
                    float d = Vector2.Distance(mouse, a + ab * t);
                    if (d <= best)
                    {
                        best = d;
                        hoverKind = HoverKind.OtherTree;
                        hoverTree = tree;
                    }
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Path edits
    // -------------------------------------------------------------------------

    /// <summary>Adds a point to the highlighted path, or starts a new tree with its base here.</summary>
    private void AddPoint(Vector3 world)
    {
        TreeSpeciesEntry entry = S.library.GetSpecies(S.speciesIndex);
        if (entry == null)
            return;
        if (ChainPool(entry, false).Count == 0)
        {
            Debug.LogWarning("Tree Builder: selected species has no trunk or split prefabs.");
            return;
        }

        int group = BeginUndoGroup("Add Tree Point");

        if (!TreeOpen)
        {
            // A new tree: its root sits on the base, carries the paths and settings, and holds the pieces.
            var root = new GameObject(GameObjectUtility.GetUniqueNameForSibling(null, "Tree"));
            root.transform.position = new Vector3(world.x, world.y, 0f);
            Undo.RegisterCreatedObjectUndo(root, "Add Tree Point");
            TreePaths tree = root.AddComponent<TreePaths>();
            tree.settings = defaults.Clone();
            tree.paths.Add(new TreePath { seed = NewSeed() });
            openTreeRoot = root;
            cachedData = tree;
            activePath = 0;
        }
        else
        {
            Undo.RecordObject(Data, "Add Tree Point");
        }

        activePath = Mathf.Clamp(activePath, 0, paths.Count - 1);
        paths[activePath].points.Add(ToLocal(world));

        Rebuild();
        Undo.CollapseUndoOperations(group);
        RefreshSceneTrees();
    }

    /// <summary>
    /// Adds a node on a path's line, splitting that segment. The line keeps its shape; branches already on the
    /// path are moved to the matching half so they stay where they were.
    /// </summary>
    private void InsertPoint(int pathIndex, int segment, float t)
    {
        List<Vector3> poly = Polyline(pathIndex);
        if (segment < 0 || segment + 1 >= poly.Count)
            return;

        int group = BeginUndoGroup("Insert Tree Point");
        Undo.RecordObject(Data, "Insert Tree Point");

        TreePath path = paths[pathIndex];
        int insertAt = path.parent < 0 ? segment + 1 : segment;
        path.points.Insert(insertAt, ToLocal(Vector3.Lerp(poly[segment], poly[segment + 1], t)));

        for (int i = pathIndex + 1; i < paths.Count; i++)
        {
            TreePath child = paths[i];
            if (child.parent != pathIndex)
                continue;
            if (child.attachSegment > segment)
            {
                child.attachSegment++;
            }
            else if (child.attachSegment == segment)
            {
                if (child.attachT < t)
                {
                    child.attachT = t > 1e-4f ? child.attachT / t : 0f;
                }
                else
                {
                    child.attachSegment++;
                    child.attachT = t < 1f - 1e-4f ? (child.attachT - t) / (1f - t) : 0f;
                }
            }
        }

        Undo.CollapseUndoOperations(group);
        SceneView.RepaintAll();
    }

    private void StartBranch(int parent, int segment, float t)
    {
        TreeSpeciesEntry entry = S.library.GetSpecies(S.speciesIndex);
        if (entry == null)
            return;
        if (!HasFork(ChainPool(entry, false)) && !HasFork(ChainPool(entry, true)))
        {
            SceneView.lastActiveSceneView?.ShowNotification(new GUIContent(
                "This species has no fork pieces to branch with.\nGive a split two Out sockets."), 3f);
            return;
        }

        int group = BeginUndoGroup("Start Tree Branch");
        Undo.RecordObject(Data, "Start Tree Branch");
        paths.Add(new TreePath { parent = parent, attachSegment = segment, attachT = t, seed = NewSeed() });
        activePath = paths.Count - 1;
        Undo.CollapseUndoOperations(group);
        SceneView.RepaintAll();
    }

    /// <summary>
    /// Removes the highlighted path's last point. A branch left with no points is removed with everything
    /// growing off it; removing the trunk's last point cancels the tree.
    /// </summary>
    private void RemoveLastPoint()
    {
        if (!TreeOpen)
            return;

        activePath = Mathf.Clamp(activePath, 0, paths.Count - 1);
        TreePath path = paths[activePath];

        if (activePath == 0 && path.points.Count <= 1)
        {
            CancelTree();
            return;
        }

        int group = BeginUndoGroup("Remove Tree Point");
        Undo.RecordObject(Data, "Remove Tree Point");

        if (path.points.Count > 0)
            path.points.RemoveAt(path.points.Count - 1);
        if (activePath > 0 && path.points.Count == 0)
            RemovePath(activePath);

        Rebuild();
        Undo.CollapseUndoOperations(group);
    }

    /// <summary>Removes a branch and every branch growing off it, keeping parent indices valid.</summary>
    private void RemovePath(int index)
    {
        var removed = new bool[paths.Count];
        removed[index] = true;
        for (int i = index + 1; i < paths.Count; i++)
            removed[i] = paths[i].parent >= 0 && removed[paths[i].parent];

        var remap = new int[paths.Count];
        var kept = new List<TreePath>();
        for (int i = 0; i < paths.Count; i++)
        {
            remap[i] = removed[i] ? -1 : kept.Count;
            if (!removed[i])
                kept.Add(paths[i]);
        }
        foreach (TreePath path in kept)
            if (path.parent >= 0)
                path.parent = remap[path.parent];

        int parent = paths[index].parent;
        paths.Clear();
        paths.AddRange(kept);
        activePath = parent >= 0 ? remap[parent] : 0;
    }

    private void Reroll()
    {
        int group = BeginUndoGroup("Reroll Tree");
        Undo.RecordObject(Data, "Reroll Tree");
        foreach (TreePath path in paths)
            path.seed = NewSeed();
        Rebuild();
        Undo.CollapseUndoOperations(group);
    }

    private void RebuildWithUndo(string name, bool recordPaths)
    {
        int group = BeginUndoGroup(name);
        if (recordPaths)
            Undo.RecordObject(Data, name);
        Rebuild();
        Undo.CollapseUndoOperations(group);
    }

    // -------------------------------------------------------------------------
    // Path geometry
    // -------------------------------------------------------------------------

    /// <summary>The open tree's path as a world-space polyline.</summary>
    private List<Vector3> Polyline(int index) => PolylineOf(Data, index);

    private Vector3 BranchStart(int index) => BranchStartOf(Data, index);

    /// <summary>
    /// A path as a world-space polyline: the trunk's own points, or a branch's start on its parent then its points.
    /// </summary>
    private static List<Vector3> PolylineOf(TreePaths tree, int index)
    {
        TreePath path = tree.paths[index];
        var poly = new List<Vector3>(path.points.Count + 1);
        if (path.parent >= 0)
            poly.Add(BranchStartOf(tree, index));
        foreach (Vector3 point in path.points)
            poly.Add(tree.transform.TransformPoint(point));
        return poly;
    }

    /// <summary>Where a branch leaves its parent's line, in world space. Follows the parent's points when they move.</summary>
    private static Vector3 BranchStartOf(TreePaths tree, int index)
    {
        TreePath path = tree.paths[index];
        if (path.parent < 0 || path.parent >= index)
            return tree.transform.position;
        List<Vector3> parent = PolylineOf(tree, path.parent);
        if (parent.Count == 0)
            return tree.transform.position;
        if (parent.Count == 1)
            return parent[0];
        if (path.attachSegment > parent.Count - 2)
            return parent[parent.Count - 1];
        int segment = Mathf.Max(0, path.attachSegment);
        return Vector3.Lerp(parent[segment], parent[segment + 1], path.attachT);
    }

    /// <summary>Distance along the parent's polyline to where this branch leaves it.</summary>
    private float BranchStartDistance(int index, List<Vector3> parentPoly)
    {
        TreePath path = paths[index];
        if (parentPoly.Count < 2)
            return 0f;

        int lastSegment = parentPoly.Count - 2;
        int segment = Mathf.Clamp(path.attachSegment, 0, lastSegment);
        float t = path.attachSegment > lastSegment ? 1f : path.attachT;

        float distance = 0f;
        for (int s = 0; s < segment; s++)
            distance += Vector3.Distance(parentPoly[s], parentPoly[s + 1]);
        return distance + Vector3.Distance(parentPoly[segment], parentPoly[segment + 1]) * t;
    }

    // -------------------------------------------------------------------------
    // Building
    // -------------------------------------------------------------------------

    /// <summary>
    /// Clears the open tree's pieces and grows it again from the paths: a base at the trunk's first point, the
    /// trunk along its path, then each branch from the fork fitted for it.
    /// </summary>
    private void Rebuild()
    {
        TreeSpeciesEntry entry = S.library != null ? S.library.GetSpecies(S.speciesIndex) : null;
        if (entry == null || paths.Count == 0 || paths[0].points.Count == 0)
            return;

        TreePaths tree = Data;

        // Trees built before pieces went straight under the root have a "Pieces" container: remove it.
        if (tree.legacyPieces != null)
        {
            DeselectIfUnder(tree, tree.legacyPieces);
            Undo.DestroyObjectImmediate(tree.legacyPieces.gameObject);
        }
        foreach (GameObject old in tree.generated)
        {
            if (old == null)
                continue;
            DeselectIfUnder(tree, old.transform);
            Undo.DestroyObjectImmediate(old);
        }
        building.Clear();

        int sortCounter = 0;
        TreePath trunk = paths[0];
        Vector3 start = ToWorld(trunk.points[0]);
        start.z = 0f;

        Random.InitState(trunk.seed);
        GameObject baseObj = RandomPick(entry.bases);
        Vector3 seamA = start + Vector3.left * 0.5f;
        Vector3 seamB = start + Vector3.right * 0.5f;

        if (baseObj != null)
        {
            TreePiece basePiece = InstantiatePiece(baseObj, ref sortCounter);
            basePiece.transform.position = start;
            TreeSocket baseOut = basePiece.GetMainOutSocket();
            if (baseOut == null)
            {
                Debug.LogWarning($"Tree Builder: base '{baseObj.name}' has no Out socket.");
            }
            else
            {
                seamA = basePiece.WorldPointA(baseOut);
                seamB = basePiece.WorldPointB(baseOut);
            }
        }

        if (trunk.points.Count >= 2)
            GrowPath(entry, 0, seamA, seamB, false, ref sortCounter);

        // Higher pieces sit closer to the camera, so where pieces overlap the one further up the tree is in front.
        Vector3 rootPosition = tree.transform.position;
        foreach (GameObject piece in building)
        {
            Vector3 p = piece.transform.position;
            Undo.RecordObject(piece.transform, "Build Tree");
            piece.transform.position = new Vector3(p.x, p.y, rootPosition.z - (p.y - rootPosition.y) * DepthPerUnit);
        }

        // Recorded last: creating and destroying objects flushes earlier records, so a list edited along the way
        // would be missed by Undo.
        Undo.RecordObject(tree, "Build Tree");
        tree.generated = new List<GameObject>(building);
        tree.legacyPieces = null;
        building.Clear();

        SceneView.RepaintAll();
    }

    /// <summary>A selected object about to be destroyed: select the tree instead so the Inspector isn't left on it.</summary>
    private static void DeselectIfUnder(TreePaths tree, Transform doomed)
    {
        if (Selection.activeTransform != null && Selection.activeTransform.IsChildOf(doomed))
            Selection.activeGameObject = tree.gameObject;
    }

    /// <summary>
    /// Grows one path from the seam (seamA, seamB), fitting a fork wherever a branch leaves it, caps its tip with
    /// a top and leaf clumps, then grows its branches from their forks' spare arms. <paramref name="limb"/> says
    /// whether the path starts above a Y-fork; it switches on partway if the path passes through one.
    /// </summary>
    private void GrowPath(TreeSpeciesEntry entry, int index, Vector3 seamA, Vector3 seamB, bool limb, ref int sortCounter)
    {
        TreePath record = paths[index];
        List<GameObject> pool = ChainPool(entry, limb);
        SplitPool(pool, out List<GameObject> plainPieces, out List<GameObject> forks);

        // After a Y-fork both arms are limbs: the rest of this path switches to the Limbs pool.
        void PassedFork(float inWidth, float mainWidth)
        {
            if (limb || mainWidth >= YForkWidthRatio * inWidth)
                return;
            limb = true;
            pool = ChainPool(entry, true);
            SplitPool(pool, out plainPieces, out forks);
        }

        List<Vector3> poly = Polyline(index);
        var path = new StrokePath(poly);

        var attachments = new List<Attachment>();
        for (int i = index + 1; i < paths.Count; i++)
        {
            if (paths[i].parent != index || paths[i].points.Count == 0)
                continue;
            Vector3 branchStart = BranchStart(i);
            Vector2 direction = ToWorld(paths[i].points[0]) - branchStart;
            attachments.Add(new Attachment
            {
                child = i,
                distance = BranchStartDistance(i, poly),
                target = branchStart,
                childDirection = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector2.up
            });
        }
        attachments.Sort((x, y) => x.distance.CompareTo(y.distance));
        var childSeams = new Dictionary<int, (Vector3 a, Vector3 b, bool limb)>();

        // Splits with a single Out are necks: a trunk that never forks narrows through one onto Limbs.
        SplitPool(CombinePools(entry.splits, null), out List<GameObject> necks, out _);
        List<GameObject> limbPieces = CombinePools(entry.limbs, null);

        int spareTips = 0;

        var state = new GrowState { seamA = seamA, seamB = seamB, progress = 0f, placedLength = 0f, window = path.Length };
        var candidates = new List<Candidate>();
        var picks = new List<Candidate>();
        int next = 0;
        int bucket = int.MinValue;
        int inBucket = 0;
        GameObject previousPrefab = null;
        bool previousCrooked = false;
        int count = 0;

        while (count < MaxPiecesPerChain)
        {
            Settle(ref state, path);

            // The last node marks where the leaves go, so the chain stops short by the cap's reach up to them.
            Random.InitState(TipSeed(record, 0));
            float endGoal = CapGeometry(PickCap(entry, SeamWidth(state)), out CapShape tipCap)
                ? path.Length - CapReach(tipCap, SeamWidth(state))
                : path.Length;

            // Fit a fork for the next branch once it is within reach of a few pieces.
            if (next < attachments.Count)
            {
                Attachment attachment = attachments[next];
                float reach = 2f * LongestSpan(plainPieces, state, path);
                if (attachment.distance - state.progress <= reach)
                {
                    next++;
                    if (!FindForkSequence(state, path, attachment, plainPieces, forks, out List<GameObject> sequence))
                    {
                        Debug.LogWarning($"Tree Builder: no fork fits where branch {attachment.child} starts; it was skipped.");
                        continue;
                    }

                    for (int i = 0; i < sequence.Count; i++)
                    {
                        float inWidth = SeamWidth(state);
                        bool wasLimb = limb;
                        if (!StepWith(sequence[i], ref state, path, out Candidate step, out PiecePose pose))
                            break;
                        PlacePiece(step, pose, ref sortCounter);
                        count++;
                        previousPrefab = step.prefab;
                        previousCrooked = step.isCrooked;

                        if (i == sequence.Count - 1)
                        {
                            TreeSocket spare = SpareOutSocket(step.data);
                            Vector3 spareA = pose.ToWorld(spare.a);
                            Vector3 spareB = pose.ToWorld(spare.b);
                            bool childLimb = wasLimb || Vector3.Distance(spareA, spareB) < YForkWidthRatio * inWidth;
                            childSeams[attachment.child] = (spareA, spareB, childLimb);
                            PassedFork(inWidth, SeamWidth(state));
                        }
                    }
                    continue;
                }
            }

            // A path still on Trunks with no fork left narrows through a neck about one limb from its end, the way
            // the hand-built single-limb trees do, so its last stretch and cap are limb-width instead of a fat trunk.
            if (!limb && next >= attachments.Count && count >= 1 && necks.Count > 0 && limbPieces.Count > 0 &&
                endGoal - state.progress <= LongestSpan(limbPieces, state, path))
            {
                candidates.Clear();
                foreach (GameObject prefab in necks)
                    if (Evaluate(prefab, state, path, out Candidate candidate))
                        candidates.Add(candidate);
                if (candidates.Count > 0)
                {
                    Random.InitState(Hash(record.seed, -1, 0));
                    Candidate neck = PickCandidate(candidates, picks, previousPrefab, previousCrooked, 0f, false);
                    PiecePose neckPose = Advance(neck, ref state);
                    PlacePiece(neck, neckPose, ref sortCounter);
                    count++;
                    previousPrefab = neck.prefab;
                    previousCrooked = neck.isCrooked;

                    // Limbs only from here: the seam is still wider than a limb, and a Split would win the width match.
                    limb = true;
                    pool = limbPieces;
                    SplitPool(pool, out plainPieces, out forks);
                    continue;
                }
            }

            candidates.Clear();
            foreach (GameObject prefab in pool)
                if (Evaluate(prefab, state, path, out Candidate candidate))
                    candidates.Add(candidate);

            if (candidates.Count == 0)
            {
                if (count == 0)
                    Debug.LogWarning("Tree Builder: no prefab in this pool has a TreePiece with an In and an Out socket.");
                break;
            }

            // Rolls are seeded by the path and by how far along it the chain is, so changing a path keeps the
            // pieces at each height wherever it can.
            int b = Mathf.FloorToInt(state.progress / SeedBucket);
            if (b != bucket)
            {
                bucket = b;
                inBucket = 0;
            }
            Random.InitState(Hash(record.seed, b, inBucket++));

            bool pendingBranches = next < attachments.Count;
            float goal = pendingBranches ? attachments[next].distance : endGoal;
            Candidate chosen = PickCandidate(candidates, picks, previousPrefab, previousCrooked, goal - state.progress, !limb);

            bool reachedEnd = endGoal - state.progress < chosen.span * 0.5f;
            if (count >= 1 && !pendingBranches && reachedEnd)
                break;

            if (count >= 1 && chosen.pose.scale < MinPieceScale)
            {
                Debug.LogWarning($"Tree Builder: stopped a chain early because '{chosen.prefab.name}' would be scaled " +
                                 $"to {chosen.pose.scale:0.00}. The species needs narrower pieces for seams this thin.");
                break;
            }

            float widthBefore = SeamWidth(state);
            PiecePose placedPose = Advance(chosen, ref state);
            PlacePiece(chosen, placedPose, ref sortCounter);
            count++;
            previousPrefab = chosen.prefab;
            previousCrooked = chosen.isCrooked;

            if (chosen.isFork)
            {
                // A fork nobody branches from (Extra Fork Chance): its spare arm gets a cap instead of a bare stub.
                TreeSocket spare = SpareOutSocket(chosen.data);
                CapTip(entry, TipSeed(record, ++spareTips), placedPose.ToWorld(spare.a), placedPose.ToWorld(spare.b),
                    ref sortCounter);
                PassedFork(widthBefore, SeamWidth(state));
            }
        }

        for (int i = next; i < attachments.Count; i++)
            Debug.LogWarning($"Tree Builder: the limb ended before reaching branch {attachments[i].child}; it was skipped.");

        CapTip(entry, TipSeed(record, 0), state.seamA, state.seamB, ref sortCounter);

        foreach (Attachment attachment in attachments)
            if (childSeams.TryGetValue(attachment.child, out (Vector3 a, Vector3 b, bool limb) seam))
                GrowPath(entry, attachment.child, seam.a, seam.b, seam.limb, ref sortCounter);
    }

    private static float SeamWidth(GrowState state) => Vector3.Distance(state.seamA, state.seamB);

    /// <summary>Seed for one tip's cap and leaves: 0 is the path's own end, 1+ are spare fork arms along it.</summary>
    private static int TipSeed(TreePath record, int tip) => Hash(record.seed, int.MaxValue, tip);

    // -------------------------------------------------------------------------
    // Caps and leaves
    // -------------------------------------------------------------------------

    /// <summary>A cap's In seam and sprite extent, in its root's local space (before the root's own scale).</summary>
    private struct CapShape
    {
        public Vector2 inMid;
        public float inWidth;
        public float topY;
        public float centerX;
        public Vector2 rootScale;

        /// <summary>The point its leaves cluster around: two-thirds of the way from the In seam to the top.</summary>
        public Vector2 LeafAnchor => Vector2.Lerp(inMid, new Vector2(centerX, topY), LeafHeight);
    }

    /// <summary>Measures a cap prefab or instance. False when it has no In socket or no sprite above it.</summary>
    private static bool CapGeometry(GameObject root, out CapShape shape)
    {
        shape = default;
        if (root == null)
            return false;
        TreePiece data = root.GetComponent<TreePiece>();
        TreeSocket inSocket = data != null ? data.GetInSocket() : null;
        if (inSocket == null)
            return false;

        Matrix4x4 toRoot = root.transform.worldToLocalMatrix;
        float top = float.MinValue, minX = float.MaxValue, maxX = float.MinValue;
        foreach (SpriteRenderer renderer in root.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (renderer.sprite == null)
                continue;
            Matrix4x4 toLocal = toRoot * renderer.transform.localToWorldMatrix;
            Bounds bounds = renderer.sprite.bounds;
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector3(i % 2 == 0 ? bounds.min.x : bounds.max.x, i < 2 ? bounds.min.y : bounds.max.y, 0f);
                Vector3 p = toLocal.MultiplyPoint3x4(corner);
                top = Mathf.Max(top, p.y);
                minX = Mathf.Min(minX, p.x);
                maxX = Mathf.Max(maxX, p.x);
            }
        }
        if (top <= inSocket.LocalMidpoint.y)
            return false;

        Vector3 rootScale = PrefabBaseScale(root.transform);
        shape = new CapShape
        {
            inMid = inSocket.LocalMidpoint,
            inWidth = Vector2.Distance(inSocket.a, inSocket.b),
            topY = top,
            centerX = (minX + maxX) * 0.5f,
            rootScale = new Vector2(rootScale.x, rootScale.y)
        };
        return true;
    }

    /// <summary>World distance from a cap's In seam to its leaf anchor, if it were snapped on a seam this wide.</summary>
    private float CapReach(CapShape cap, float seamWidth)
    {
        Vector2 baseScale = new Vector2(Mathf.Abs(cap.rootScale.x), Mathf.Abs(cap.rootScale.y));
        float socketWidth = cap.inWidth * baseScale.x;
        float scale = S.scaleToFit && socketWidth > 1e-5f ? FitWidth(seamWidth) / socketWidth : 1f;
        return Vector2.Scale(cap.LeafAnchor - cap.inMid, baseScale).magnitude * scale;
    }

    /// <summary>
    /// A cap from Tops whose In seam best fits a seam this wide (same width rule as the other pieces), picked at
    /// random among the close fits. Keeps a wide limb from getting a narrow cap blown up to twice its size.
    /// </summary>
    private GameObject PickCap(TreeSpeciesEntry entry, float seamWidth)
    {
        var fits = new List<(GameObject prefab, float mismatch)>();
        float best = float.MaxValue;
        if (entry.tops != null)
        {
            foreach (GameObject prefab in entry.tops)
            {
                if (!CapGeometry(prefab, out CapShape cap))
                    continue;
                float socketWidth = cap.inWidth * Mathf.Abs(cap.rootScale.x);
                float mismatch = S.scaleToFit && socketWidth > 1e-5f ? Mathf.Abs(Mathf.Log(FitWidth(seamWidth) / socketWidth)) : 0f;
                fits.Add((prefab, mismatch));
                best = Mathf.Min(best, mismatch);
            }
        }
        fits.RemoveAll(fit => fit.mismatch > best + WidthTolerance);
        return fits.Count > 0 ? fits[Random.Range(0, fits.Count)].prefab : RandomPick(entry.tops);
    }

    /// <summary>Finishes a tip: a cap from Tops snapped on the seam, then its leaf clumps.</summary>
    private void CapTip(TreeSpeciesEntry entry, int seed, Vector3 seamA, Vector3 seamB, ref int sortCounter)
    {
        Random.InitState(seed);
        GameObject topPrefab = PickCap(entry, Vector3.Distance(seamA, seamB));
        if (topPrefab == null)
            return;
        TreePiece top = InstantiatePiece(topPrefab, ref sortCounter);
        if (!AlignPieceIn(top, seamA, seamB))
        {
            building.Remove(top.gameObject);
            Undo.DestroyObjectImmediate(top.gameObject);
            return;
        }
        PlaceLeaves(entry, top);
    }

    /// <summary>
    /// Puts leaf clumps on a cap the way the hand-built trees have them: usually 2 (sometimes 1 or 3), two-thirds
    /// of the way up the cap, spread sideways, upright with a slight tilt, at their own prefab scale, and never
    /// the same clump twice on one cap.
    /// </summary>
    private void PlaceLeaves(TreeSpeciesEntry entry, TreePiece top)
    {
        var pool = new List<GameObject>();
        if (entry.leaves != null)
            foreach (GameObject leaf in entry.leaves)
                if (leaf != null && !pool.Contains(leaf))
                    pool.Add(leaf);
        if (pool.Count == 0 || !CapGeometry(top.gameObject, out CapShape cap))
            return;

        float roll = Random.value;
        int count = Mathf.Min(pool.Count, roll < 0.23f ? 1 : roll < 0.89f ? 2 : 3);
        float[] spread = LeafSpread[count - 1];
        float side = Random.value < 0.5f ? -1f : 1f;

        Transform capTransform = top.transform;
        Vector3 anchor = capTransform.TransformPoint(cap.LeafAnchor);
        float reach = Vector3.Distance(capTransform.TransformPoint(cap.inMid), anchor);
        Vector3 up = capTransform.up;
        Vector3 right = capTransform.right;

        for (int i = 0; i < count; i++)
        {
            int pick = Random.Range(0, pool.Count);
            GameObject prefab = pool[pick];
            pool.RemoveAt(pick);

            var leaf = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            leaf.transform.SetParent(Data.transform, true);
            Undo.RegisterCreatedObjectUndo(leaf, "Place Leaves");
            building.Add(leaf);

            float width = 0f;
            foreach (SpriteRenderer renderer in leaf.GetComponentsInChildren<SpriteRenderer>())
                width = Mathf.Max(width, renderer.bounds.size.x);

            Vector3 position = anchor
                               + right * ((side * spread[i] + Random.Range(-0.04f, 0.04f)) * width)
                               + up * (Random.Range(-0.15f, 0.15f) * reach);
            leaf.transform.position = new Vector3(position.x, position.y, 0f);
            leaf.transform.rotation = Quaternion.Euler(0f, 0f, Random.Range(-8f, 4f));

            if (S.overrideSortingOrder)
                foreach (SpriteRenderer renderer in leaf.GetComponentsInChildren<SpriteRenderer>())
                    renderer.sortingOrder = S.baseSortingOrder + LeafSortingOffset + i;
        }
    }

    /// <summary>How far a candidate's scale is from 1, as |ln scale|. 0 means its In seam matches exactly.</summary>
    private static float WidthMismatch(Candidate candidate) => Mathf.Abs(Mathf.Log(Mathf.Max(candidate.pose.scale, 1e-4f)));

    /// <summary>
    /// Keeps the pieces whose width matches the seam (within <see cref="WidthTolerance"/> of the best match),
    /// rolls fork or not (Extra Fork Chance), on trunks drops crooked pieces unless the path bends past Crooked
    /// Above (and the last piece wasn't crooked), avoids repeating the last prefab, keeps the lengths that cover
    /// <paramref name="remaining"/> in the fewest even pieces, then picks at random among those whose natural lean
    /// is within Variety Tolerance of the best fit. Each filter falls back when it would leave nothing.
    /// </summary>
    private Candidate PickCandidate(List<Candidate> candidates, List<Candidate> picks, GameObject previousPrefab,
        bool previousCrooked, float remaining, bool gateCrooked)
    {
        float bestWidth = float.MaxValue;
        foreach (Candidate candidate in candidates)
            bestWidth = Mathf.Min(bestWidth, WidthMismatch(candidate));

        var widthMatched = new List<Candidate>();
        foreach (Candidate candidate in candidates)
            if (WidthMismatch(candidate) <= bestWidth + WidthTolerance)
                widthMatched.Add(candidate);

        bool wantFork = Random.value < S.extraForkChance;
        bool groupExists = false;
        foreach (Candidate candidate in widthMatched)
            groupExists |= candidate.isFork == wantFork;

        var group = new List<Candidate>();
        foreach (Candidate candidate in widthMatched)
            if (!groupExists || candidate.isFork == wantFork)
                group.Add(candidate);

        // On trunks, crooked pieces only where a straight one can't follow the path without a big bend at its joint.
        // Limbs skip this: the hand-built limbs are mostly the crooked 2nd Trunks.
        float bestStraightTurn = float.MaxValue;
        foreach (Candidate candidate in group)
            if (!candidate.isCrooked)
                bestStraightTurn = Mathf.Min(bestStraightTurn, Mathf.Abs(candidate.turn));
        bool hasStraight = bestStraightTurn < float.MaxValue;
        bool allowCrooked = !gateCrooked || !S.followPath || !hasStraight ||
                            (!previousCrooked && bestStraightTurn > S.crookedAbove);
        var beforeGate = new List<Candidate>(group);
        if (!allowCrooked)
            group.RemoveAll(candidate => candidate.isCrooked);

        // If the only straight piece left is the one just placed, a crooked piece beats a visible repeat.
        if (previousPrefab != null && !previousCrooked && !group.Exists(candidate => candidate.prefab != previousPrefab))
        {
            List<Candidate> others = beforeGate.FindAll(candidate => candidate.prefab != previousPrefab);
            if (others.Count > 0)
                group = others;
        }

        // The same prefab twice in a row reads as a repeat; take another when there is one.
        if (previousPrefab != null && group.Exists(candidate => candidate.prefab != previousPrefab))
            group.RemoveAll(candidate => candidate.prefab == previousPrefab);

        // Fewest pieces that cover what is left, at even lengths: keep the pieces closest to that length, so a
        // stretch one long piece can cover gets one long piece instead of a stack of short ones.
        if (remaining > 0f && group.Count > 1)
        {
            float longest = 0f;
            foreach (Candidate candidate in group)
                longest = Mathf.Max(longest, candidate.span);
            int pieceCount = Mathf.Max(1, Mathf.CeilToInt(remaining / (longest * 1.1f)));
            float ideal = remaining / pieceCount;
            float bestFill = float.MaxValue;
            foreach (Candidate candidate in group)
                bestFill = Mathf.Min(bestFill, Mathf.Abs(candidate.span - ideal));
            group.RemoveAll(candidate => Mathf.Abs(candidate.span - ideal) > bestFill + FillTolerance * longest);
        }

        float bestTurn = float.MaxValue;
        foreach (Candidate candidate in group)
            bestTurn = Mathf.Min(bestTurn, Mathf.Abs(candidate.turn));

        picks.Clear();
        foreach (Candidate candidate in group)
            if (Mathf.Abs(candidate.turn) <= bestTurn + S.varietyTolerance)
                picks.Add(candidate);

        return picks[Random.Range(0, picks.Count)];
    }

    /// <summary>
    /// Tries every run of up to <see cref="MaxFillPieces"/> width-matched plain pieces followed by one fork,
    /// simulated exactly as they would be placed, and returns the run whose fork's spare arm lands closest to the
    /// branch's start. Forks that fit the seam's width and whose spare arm faces the branch are preferred.
    /// </summary>
    private bool FindForkSequence(GrowState start, StrokePath path, Attachment attachment, List<GameObject> plainPieces,
        List<GameObject> forks, out List<GameObject> best)
    {
        best = null;
        float bestScore = float.MaxValue;
        SearchForks(start, path, attachment, plainPieces, forks, new List<GameObject>(), ref best, ref bestScore);
        return best != null;
    }

    private void SearchForks(GrowState state, StrokePath path, Attachment attachment, List<GameObject> plainPieces,
        List<GameObject> forks, List<GameObject> current, ref List<GameObject> best, ref float bestScore)
    {
        foreach (GameObject fork in forks)
        {
            GrowState after = state;
            if (!StepWith(fork, ref after, path, out Candidate step, out PiecePose pose) || step.pose.scale < MinPieceScale)
                continue;
            TreeSocket spare = SpareOutSocket(step.data);
            if (spare == null)
                continue;

            // Prefer forks that fit the seam and whose continuing arm keeps the limb's width: a side-branch fork
            // lets the trunk carry on thick, a Y-fork halves it for everything above.
            Vector2 spareMid = pose.ToWorld(spare.LocalMidpoint);
            float seamWidth = Mathf.Max(Vector3.Distance(state.seamA, state.seamB), 1e-4f);
            float mainWidth = Mathf.Max(Vector3.Distance(after.seamA, after.seamB), 1e-4f);
            float score = Vector2.Distance(spareMid, attachment.target)
                          + ForkWidthWeight * WidthMismatch(step)
                          + ForkWidthWeight * Mathf.Abs(Mathf.Log(mainWidth / seamWidth))
                          + FillerPenalty * seamWidth * current.Count;

            Vector2 mainAxis = (Vector2)((after.seamA + after.seamB) * 0.5f) - (Vector2)step.pivot;
            Vector2 spareAxis = spareMid - (Vector2)step.pivot;
            if (Cross(mainAxis, spareAxis) * Cross(mainAxis, attachment.childDirection) < 0f)
                score += WrongSidePenalty;

            if (score < bestScore)
            {
                bestScore = score;
                best = new List<GameObject>(current) { fork };
            }
        }

        if (current.Count >= MaxFillPieces)
            return;

        // Only width-matched plain pieces fill the gap, the same rule normal growth uses.
        GrowState settled = state;
        Settle(ref settled, path);
        float bestWidth = float.MaxValue;
        foreach (GameObject piece in plainPieces)
            if (Evaluate(piece, settled, path, out Candidate candidate))
                bestWidth = Mathf.Min(bestWidth, WidthMismatch(candidate));

        // Same rules as normal growth: no crooked filler when a straight piece fits, and no piece twice running.
        bool straightFits = false;
        foreach (GameObject piece in plainPieces)
            if (Evaluate(piece, settled, path, out Candidate candidate) && !candidate.isCrooked &&
                WidthMismatch(candidate) <= bestWidth + WidthTolerance)
                straightFits = true;

        foreach (GameObject piece in plainPieces)
        {
            if (current.Count > 0 && current[current.Count - 1] == piece)
                continue;
            GrowState after = state;
            if (!StepWith(piece, ref after, path, out Candidate step, out _) || step.pose.scale < MinPieceScale)
                continue;
            if (WidthMismatch(step) > bestWidth + WidthTolerance || (straightFits && step.isCrooked))
                continue;
            current.Add(piece);
            SearchForks(after, path, attachment, plainPieces, forks, current, ref best, ref bestScore);
            current.RemoveAt(current.Count - 1);
        }
    }

    /// <summary>Longest span any of these pieces would have at the current seam, or 0.</summary>
    private float LongestSpan(List<GameObject> pieces, GrowState state, StrokePath path)
    {
        float longest = 0f;
        foreach (GameObject prefab in pieces)
            if (Evaluate(prefab, state, path, out Candidate candidate))
                longest = Mathf.Max(longest, candidate.span);
        return longest;
    }

    // -------------------------------------------------------------------------
    // Growth steps (shared by placement and the fork search so both agree exactly)
    // -------------------------------------------------------------------------

    /// <summary>
    /// Updates how far along the path the chain has got. Never less than the length already placed, so a chain
    /// that has swung off the line still moves its aim point forward instead of circling, and every chain ends
    /// once it has used up the path's length.
    /// </summary>
    private void Settle(ref GrowState state, StrokePath path)
    {
        Vector3 seamMid = (state.seamA + state.seamB) * 0.5f;
        state.progress = S.followPath
            ? Mathf.Max(path.Project(seamMid, state.progress, state.progress + state.window), state.placedLength)
            : state.placedLength;
    }

    /// <summary>Snaps the prefab onto the current seam in memory and measures how far it would need to turn.</summary>
    private bool Evaluate(GameObject prefab, GrowState state, StrokePath path, out Candidate candidate)
    {
        candidate = default;
        if (prefab == null)
            return false;
        TreePiece data = prefab.GetComponent<TreePiece>();
        if (data == null || !ComputeAlignment(data, state.seamA, state.seamB, out PiecePose pose))
            return false;
        TreeSocket outSocket = data.GetMainOutSocket();
        if (outSocket == null)
            return false;

        Vector3 inMid = pose.ToWorld(data.GetInSocket().LocalMidpoint);
        Vector3 outMid = pose.ToWorld(outSocket.LocalMidpoint);
        Vector2 axis = outMid - inMid;
        float span = axis.magnitude;
        if (span < 0.01f)
            return false;

        float turn = 0f;
        if (S.followPath && path.Length > 0.001f)
        {
            Vector2 aim = path.PointAt(state.progress + span) - (Vector2)inMid;
            if (aim.sqrMagnitude > 1e-6f)
                turn = Vector2.SignedAngle(axis, aim);
        }

        candidate = new Candidate
        {
            prefab = prefab,
            data = data,
            pose = pose,
            pivot = inMid,
            span = span,
            turn = turn,
            isFork = SpareOutSocket(data) != null,
            isCrooked = Vector2.Angle(data.GetInSocket().b - data.GetInSocket().a, outSocket.b - outSocket.a) > CrookedPieceAngle
        };
        return true;
    }

    /// <summary>Bends the candidate toward the path and moves the state onto its main Out seam.</summary>
    private PiecePose Advance(Candidate candidate, ref GrowState state)
    {
        float bend = Mathf.Clamp(candidate.turn, -S.maxBendPerPiece, S.maxBendPerPiece);
        PiecePose pose = candidate.pose.RotatedAround(candidate.pivot, bend);
        TreeSocket outSocket = candidate.data.GetMainOutSocket();
        state.seamA = pose.ToWorld(outSocket.a);
        state.seamB = pose.ToWorld(outSocket.b);
        state.placedLength += candidate.span;
        state.window = candidate.span * 3f;
        return pose;
    }

    private bool StepWith(GameObject prefab, ref GrowState state, StrokePath path, out Candidate candidate, out PiecePose pose)
    {
        Settle(ref state, path);
        pose = default;
        if (!Evaluate(prefab, state, path, out candidate))
            return false;
        pose = Advance(candidate, ref state);
        return true;
    }

    private void PlacePiece(Candidate candidate, PiecePose pose, ref int sortCounter)
    {
        TreePiece piece = InstantiatePiece(candidate.prefab, ref sortCounter);
        ApplyPose(piece, pose);
    }

    // -------------------------------------------------------------------------
    // Pieces
    // -------------------------------------------------------------------------

    /// <summary>Where a piece's root sits: world position, rotation and uniform scale.</summary>
    private struct PiecePose
    {
        public Vector3 position;
        public Quaternion rotation;
        public float scale;

        /// <summary>The prefab root's own X/Y scale, kept under the fitted scale so pre-scaled art isn't squashed.</summary>
        public Vector2 baseScale;

        public Vector3 ToWorld(Vector2 local) =>
            position + rotation * (new Vector3(local.x * baseScale.x, local.y * baseScale.y, 0f) * scale);

        /// <summary>This pose turned about a world pivot by degrees around Z.</summary>
        public PiecePose RotatedAround(Vector3 pivot, float degrees)
        {
            Quaternion turn = Quaternion.Euler(0f, 0f, degrees);
            return new PiecePose
            {
                position = pivot + turn * (position - pivot),
                rotation = turn * rotation,
                scale = scale,
                baseScale = baseScale
            };
        }
    }

    /// <summary>
    /// Positions, rotates and (optionally) uniformly scales <paramref name="piece"/> so
    /// its In socket's two points land exactly on the target seam (worldA, worldB).
    /// Returns false if the piece has no In socket.
    /// </summary>
    private bool AlignPieceIn(TreePiece piece, Vector3 worldA, Vector3 worldB)
    {
        if (!ComputeAlignment(piece, worldA, worldB, out PiecePose pose))
            return false;
        ApplyPose(piece, pose);
        return true;
    }

    private static void ApplyPose(TreePiece piece, PiecePose pose)
    {
        Undo.RecordObject(piece.transform, "Align Tree Piece");
        piece.transform.rotation = pose.rotation;
        piece.transform.localScale = new Vector3(pose.baseScale.x * pose.scale, pose.baseScale.y * pose.scale, 1f);
        piece.transform.position = new Vector3(pose.position.x, pose.position.y, 0f);
    }

    /// <summary>
    /// The pose that puts <paramref name="piece"/>'s In socket on the seam (worldA, worldB). Reads only socket
    /// data, so it works on a prefab asset before anything is instantiated.
    /// </summary>
    private bool ComputeAlignment(TreePiece piece, Vector3 worldA, Vector3 worldB, out PiecePose pose)
    {
        pose = default;
        TreeSocket inSocket = piece.GetInSocket();
        if (inSocket == null)
            return false;

        Vector3 rootScale = PrefabBaseScale(piece.transform);
        Vector2 baseScale = new Vector2(rootScale.x, rootScale.y);
        Vector2 localA = Vector2.Scale(inSocket.a, baseScale);
        Vector2 localB = Vector2.Scale(inSocket.b, baseScale);
        Vector2 u = localB - localA;
        Vector3 v = worldB - worldA;

        float uLen = u.magnitude;
        float vLen = v.magnitude;

        float scale = 1f;
        if (S.scaleToFit && uLen > 1e-5f)
            scale = FitWidth(vLen) / uLen;

        float thetaTarget = Mathf.Atan2(v.y, v.x);
        float thetaLocal = Mathf.Atan2(u.y, u.x);
        float thetaDeg = (thetaTarget - thetaLocal) * Mathf.Rad2Deg;
        Quaternion rotation = Quaternion.Euler(0f, 0f, thetaDeg);

        // Centre the In seam on the target seam, so a piece held at Min Thickness overhangs it evenly on both sides.
        Vector2 localMid = (localA + localB) * 0.5f;
        Vector3 position = (worldA + worldB) * 0.5f - rotation * (new Vector3(localMid.x, localMid.y, 0f) * scale);

        pose = new PiecePose { position = position, rotation = rotation, scale = scale, baseScale = baseScale };
        return true;
    }

    /// <summary>The width a piece is fitted to on a seam this wide: the seam's own width, but never under Min Thickness.</summary>
    private float FitWidth(float seamWidth) => S.scaleToFit ? Mathf.Max(seamWidth, S.minThickness) : seamWidth;

    /// <summary>The root scale the prefab asset was authored with (an instance's own scale may already be changed).</summary>
    private static Vector3 PrefabBaseScale(Transform piece)
    {
        Transform source = PrefabUtility.IsPartOfPrefabInstance(piece)
            ? PrefabUtility.GetCorrespondingObjectFromSource(piece)
            : null;
        return source != null ? source.localScale : piece.localScale;
    }

    /// <summary>Places a prefab directly under the open tree's root and lists it as generated.</summary>
    private TreePiece InstantiatePiece(GameObject prefab, ref int sortCounter)
    {
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        instance.transform.SetParent(Data.transform, true);
        Undo.RegisterCreatedObjectUndo(instance, "Place Tree Piece");
        building.Add(instance);

        TreePiece piece = instance.GetComponent<TreePiece>();
        if (piece == null)
        {
            Debug.LogWarning($"Tree Builder: prefab '{prefab.name}' has no TreePiece component; " +
                             "it will be placed at its pivot without socket alignment.");
        }

        if (S.overrideSortingOrder)
        {
            SpriteRenderer renderer = instance.GetComponentInChildren<SpriteRenderer>();
            if (renderer != null)
                renderer.sortingOrder = S.baseSortingOrder + sortCounter;
        }
        sortCounter++;

        return piece != null ? piece : instance.AddComponent<TreePiece>();
    }

    /// <summary>A fork's second Out socket (the one the chain does not continue through), or null.</summary>
    private static TreeSocket SpareOutSocket(TreePiece piece)
    {
        TreeSocket main = piece.GetMainOutSocket();
        foreach (TreeSocket socket in piece.GetOutSockets())
            if (socket != main)
                return socket;
        return null;
    }

    /// <summary>
    /// Below the first Y-fork a chain grows from Trunks and Splits; above it from Limbs and Splits, or from Trunks
    /// and Splits when Limbs is empty.
    /// </summary>
    private static List<GameObject> ChainPool(TreeSpeciesEntry entry, bool limb)
    {
        if (limb && CombinePools(entry.limbs, null).Count > 0)
            return CombinePools(entry.limbs, entry.splits);
        return CombinePools(entry.trunks, entry.splits);
    }

    private static void SplitPool(List<GameObject> pool, out List<GameObject> plainPieces, out List<GameObject> forks)
    {
        plainPieces = new List<GameObject>();
        forks = new List<GameObject>();
        foreach (GameObject prefab in pool)
        {
            TreePiece data = prefab.GetComponent<TreePiece>();
            if (data == null)
                continue;
            if (SpareOutSocket(data) != null)
                forks.Add(prefab);
            else
                plainPieces.Add(prefab);
        }
    }

    private static bool HasFork(List<GameObject> pool)
    {
        SplitPool(pool, out _, out List<GameObject> forks);
        return forks.Count > 0;
    }

    // -------------------------------------------------------------------------
    // Tree lifecycle
    // -------------------------------------------------------------------------

    /// <summary>Stops editing. The paths stay on the tree, so it can be reopened any time.</summary>
    private void CommitTree()
    {
        openTreeRoot = null;
        cachedData = null;
        activePath = 0;
        SceneView.RepaintAll();
        Repaint();
    }

    /// <summary>Deletes the open tree entirely (undoable).</summary>
    private void CancelTree()
    {
        int group = BeginUndoGroup("Delete Tree");
        if (openTreeRoot != null)
            Undo.DestroyObjectImmediate(openTreeRoot);
        openTreeRoot = null;
        cachedData = null;
        activePath = 0;
        Undo.CollapseUndoOperations(group);
        RefreshSceneTrees();
        Repaint();
    }

    private static int BeginUndoGroup(string name)
    {
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName(name);
        return Undo.GetCurrentGroup();
    }

    // -------------------------------------------------------------------------
    // Scene overlay
    // -------------------------------------------------------------------------

    /// <summary>
    /// Draws every path with its points (the highlighted path thicker), where a branch would start under the
    /// mouse, and a dotted preview of the next segment when clicking would add a point.
    /// </summary>
    private void DrawOverlay(Vector2 mouse)
    {
        DrawOtherTrees();
        if (!TreeOpen)
            return;

        for (int i = 0; i < paths.Count; i++)
        {
            List<Vector3> poly = Polyline(i);
            Color color = i == 0 ? TrunkColor : BranchColor;
            bool active = i == activePath;

            Handles.color = active ? color : new Color(color.r, color.g, color.b, 0.55f);
            if (poly.Count >= 2)
                Handles.DrawAAPolyLine(active ? 5f : 3f, poly.ToArray());

            if (paths[i].parent >= 0 && poly.Count > 0)
                Handles.DrawWireDisc(poly[0], Vector3.forward, HandleUtility.GetHandleSize(poly[0]) * 0.07f);

            List<Vector3> points = paths[i].points;
            for (int j = 0; j < points.Count; j++)
            {
                bool hovered = hoverKind == HoverKind.Point && hoverPath == i && hoverPoint == j;
                Vector3 node = ToWorld(points[j]);
                float size = HandleUtility.GetHandleSize(node) * (hovered ? 0.1f : 0.065f);
                Handles.DrawSolidDisc(node, Vector3.forward, size);
            }
        }

        if (dragPath >= 0)
            return;

        if (hoverKind == HoverKind.Point)
        {
            bool last = hoverPoint == paths[hoverPath].points.Count - 1;
            Handles.Label(ToWorld(paths[hoverPath].points[hoverPoint]), last ? "  click: continue  ·  drag: move" : "  click: branch  ·  drag: move");
        }
        else if (hoverKind == HoverKind.Line)
        {
            Handles.color = hoverPath == 0 ? TrunkColor : BranchColor;
            Handles.DrawWireDisc(hoverWorld, Vector3.forward, HandleUtility.GetHandleSize(hoverWorld) * 0.065f);
            Handles.Label(hoverWorld, "  click: add node");
        }
        else if (hoverKind == HoverKind.None)
        {
            List<Vector3> activePoly = Polyline(Mathf.Clamp(activePath, 0, paths.Count - 1));
            if (activePoly.Count > 0)
            {
                Handles.color = activePath == 0 ? TrunkColor : BranchColor;
                Handles.DrawDottedLine(activePoly[activePoly.Count - 1], MouseToWorld(mouse), 4f);
            }
        }
    }

    /// <summary>Faint paths for every other built tree, so they can be clicked to reopen.</summary>
    private void DrawOtherTrees()
    {
        foreach (TreePaths tree in sceneTrees)
        {
            if (tree == null || tree.gameObject == openTreeRoot)
                continue;
            bool hovered = hoverKind == HoverKind.OtherTree && hoverTree == tree;
            Handles.color = new Color(1f, 1f, 1f, hovered ? 0.9f : 0.3f);
            for (int i = 0; i < tree.paths.Count; i++)
            {
                List<Vector3> poly = PolylineOf(tree, i);
                if (poly.Count >= 2)
                    Handles.DrawAAPolyLine(hovered ? 4f : 2f, poly.ToArray());
                foreach (Vector3 node in poly)
                    Handles.DrawSolidDisc(node, Vector3.forward, HandleUtility.GetHandleSize(node) * 0.035f);
            }
            if (hovered && tree.paths.Count > 0 && tree.paths[0].points.Count > 0)
                Handles.Label(tree.transform.TransformPoint(tree.paths[0].points[0]), $"  click: edit {tree.name}");
        }
    }

    // -------------------------------------------------------------------------
    // Utility
    // -------------------------------------------------------------------------

    private static Vector3 MouseToWorld(Vector2 mousePosition)
    {
        Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);
        Plane plane = new Plane(Vector3.forward, Vector3.zero);
        if (plane.Raycast(ray, out float enter))
        {
            Vector3 point = ray.GetPoint(enter);
            return new Vector3(point.x, point.y, 0f);
        }
        return new Vector3(ray.origin.x, ray.origin.y, 0f);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    private static int Hash(int seed, int a, int b)
    {
        unchecked
        {
            int h = seed;
            h = h * 31 + a;
            h = h * 31 + b;
            return h ^ (h >> 15);
        }
    }

    private static int NewSeed() => System.Guid.NewGuid().GetHashCode();

    private static List<GameObject> CombinePools(List<GameObject> a, List<GameObject> b)
    {
        var result = new List<GameObject>();
        if (a != null)
        {
            foreach (GameObject go in a)
                if (go != null)
                    result.Add(go);
        }
        if (b != null)
        {
            foreach (GameObject go in b)
                if (go != null)
                    result.Add(go);
        }
        return result;
    }

    private static GameObject RandomPick(List<GameObject> pool)
    {
        if (pool == null || pool.Count == 0)
            return null;

        // Build a compact list of non-null entries so empty slots don't bias the roll.
        var valid = new List<GameObject>(pool.Count);
        foreach (GameObject go in pool)
            if (go != null)
                valid.Add(go);

        if (valid.Count == 0)
            return null;

        return valid[Random.Range(0, valid.Count)];
    }

    /// <summary>A path as a polyline measured by distance along it from the first point.</summary>
    private class StrokePath
    {
        private readonly List<Vector2> points = new List<Vector2>();
        private readonly List<float> distances = new List<float>();

        public float Length => distances[distances.Count - 1];

        public StrokePath(List<Vector3> polyline)
        {
            foreach (Vector3 raw in polyline)
            {
                Vector2 point = raw;
                if (points.Count > 0 && Vector2.Distance(points[points.Count - 1], point) < 1e-4f)
                    continue;
                distances.Add(points.Count == 0 ? 0f : distances[distances.Count - 1] + Vector2.Distance(points[points.Count - 1], point));
                points.Add(point);
            }
            if (points.Count == 0)
            {
                points.Add(Vector2.zero);
                distances.Add(0f);
            }
        }

        /// <summary>The point this far along the path. Past the end it carries on along the last segment.</summary>
        public Vector2 PointAt(float distance)
        {
            if (points.Count == 1 || distance <= 0f)
                return points[0];

            int last = points.Count - 1;
            if (distance >= Length)
            {
                Vector2 direction = (points[last] - points[last - 1]).normalized;
                return points[last] + direction * (distance - Length);
            }

            for (int i = 1; i <= last; i++)
            {
                if (distances[i] < distance)
                    continue;
                float t = Mathf.InverseLerp(distances[i - 1], distances[i], distance);
                return Vector2.Lerp(points[i - 1], points[i], t);
            }
            return points[last];
        }

        /// <summary>
        /// Distance along the path of the point nearest to <paramref name="world"/>, searching only between
        /// <paramref name="from"/> and <paramref name="to"/> so a path that loops back is not jumped across.
        /// Never returns less than <paramref name="from"/>.
        /// </summary>
        public float Project(Vector2 world, float from, float to)
        {
            if (points.Count == 1)
                return 0f;

            float best = from;
            float bestSqr = (PointAt(from) - world).sqrMagnitude;
            for (int i = 1; i < points.Count; i++)
            {
                float segStart = distances[i - 1];
                float segEnd = distances[i];
                if (segEnd < from || segStart > to)
                    continue;

                Vector2 a = points[i - 1];
                Vector2 ab = points[i] - a;
                float t = Mathf.Clamp01(Vector2.Dot(world - a, ab) / ab.sqrMagnitude);
                float distance = Mathf.Clamp(Mathf.Lerp(segStart, segEnd, t), from, to);
                float sqr = (PointAt(distance) - world).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = distance;
                }
            }
            return best;
        }
    }
}
