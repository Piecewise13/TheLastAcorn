using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

public enum MotherNodeKind : byte { Surface, Climb }

/// <summary>Walk, Climb and Mount are ground moves. Everything from Jump on is a move through the air.</summary>
public enum MotherMoveKind : byte { Walk, Climb, Mount, Jump, WalkOff, Leap, Drop }

public enum MotherAirMode : byte { Rise, Fall, Glide }

/// <summary>
/// Everything needed to replay one move through the air. The flight is not stored: it is
/// re-simulated from these values with <see cref="MotherNavGraph.Replay"/>, which gives exactly the
/// path the planner checked against the level.
/// </summary>
public struct MotherAirLaunch
{
    public Vector2 startFeet;
    public Vector2 velocity;
    /// <summary>Sideways stick held from takeoff, -1 to 1.</summary>
    public float inputX;
    /// <summary>Which way she faces, and so which way a glide pulls.</summary>
    public float facing;
    /// <summary>Glide held from takeoff. It starts once she is coming down, like the player's.</summary>
    public bool holdGlide;
    /// <summary>Step at which the glide is let go of, or -1 to glide until she lands.</summary>
    public int releaseStep;
    /// <summary>Sideways stick after the glide is let go of.</summary>
    public float releaseInputX;
    /// <summary>Physics steps from takeoff to touchdown or grab.</summary>
    public int steps;
    /// <summary>True when the move ends grabbing a trunk rather than landing on a surface.</summary>
    public bool endsInGrab;
    public bool glides;
}

public struct MotherNavEdge
{
    public int to;
    public float cost;
    public MotherMoveKind kind;
    public MotherAirLaunch air;

    public bool IsAir => kind >= MotherMoveKind.Jump;
}

public sealed class MotherNavNode
{
    public int index;
    public MotherNodeKind kind;

    /// <summary>Where her pivot sits at this node.</summary>
    public Vector2 pivot;

    /// <summary>Where her feet are. On a surface node this is on the surface.</summary>
    public Vector2 feet;

    /// <summary>
    /// Surface nodes: the run of surface she can walk along without leaving the ground.
    /// Climb nodes: the trunk (every grip point she can reach without letting go).
    /// </summary>
    public int component;

    /// <summary>The collider this surface node stands on. Null for climb nodes.</summary>
    public Collider2D collider;

    /// <summary>Surface: the last point of the walkable run on that side. Climb: the trunk's edge.</summary>
    public bool leftEnd, rightEnd;

    public int gridX, gridY;

    public readonly List<MotherNavEdge> edges = new List<MotherNavEdge>();

    /// <summary>Jumps, falls, leaps and glides from this node. Null until first asked for.</summary>
    public List<MotherNavEdge> airEdges;
}

/// <summary>A planned route: the nodes visited and the edge taken out of each one.</summary>
public sealed class MotherRoute
{
    public readonly List<int> nodes = new List<int>();
    public readonly List<MotherNavEdge> edges = new List<MotherNavEdge>();
    public bool reachedGoal;
    public int expanded;
    public float searchMilliseconds;
    public float Cost;
}

/// <summary>
/// The mother squirrel's map of a level, built from its colliders when she first needs it:
/// <list type="bullet">
/// <item>Surface nodes: standing spots along the top of everything on the ground layers, linked by
/// walking. The last spot of each walkable run is marked, because long jumps leave from there.</item>
/// <item>Climb nodes: a grid of grip points inside every climbable trunk, linked upward (straight and
/// diagonal), because like the player she can only climb up. To come down she lets go.</item>
/// <item>Air edges: jumps, walk-offs, leaps, drops and glides. Each one is simulated step by step with
/// the player's physics (gravity scales, air control, glide steering) and checked against the
/// level. It ends where it touches down on a surface or grabs a trunk. They are worked out the
/// first time a node is reached in a search, and kept.</item>
/// </list>
/// Routes are found with A*.
/// </summary>
public sealed class MotherNavGraph
{
    private const float SurfaceLift = 0.02f;
    private const float OccupancyProbe = 0.15f;
    private const float StandLift = 0.45f;
    private const float BodyLift = 0.3f;
    private const float CrossColliderRise = 0.5f;
    private const float OwnSurfaceGraceTime = 0.15f;
    private const float MinGrabTime = 0.12f;
    private const float LandSnapRadius = 1.1f;
    private const float LandTime = 0.1f;

    private readonly MotherMoveProfile profile;
    private readonly MotherNavSettings settings;

    public readonly List<MotherNavNode> Nodes = new List<MotherNavNode>();

    public float Dt { get; private set; }
    public float Gravity { get; private set; }
    public bool IsBuilt { get; private set; }
    public float BuildMilliseconds { get; private set; }
    public int SurfaceCount { get; private set; }
    public int ClimbCount { get; private set; }
    public int AirEdgesGenerated { get; private set; }
    public int NodesWithAirEdges { get; private set; }

    /// <summary>Seconds she spends landing at the end of an air move, sliding onto the node.</summary>
    public static float LandDuration => LandTime;

    private PhysicsScene2D physics;
    private float cosSlope;
    private float tanSlope;
    private float killY;
    private ContactFilter2D groundFilter;
    private ContactFilter2D solidFilter;
    private ContactFilter2D climbFilter;
    private int platformMask;

    private float surfaceCellSize;
    private readonly Dictionary<long, List<int>> surfaceCells = new Dictionary<long, List<int>>();
    private readonly Dictionary<long, int> climbCells = new Dictionary<long, int>();

    private readonly List<RaycastHit2D> hits = new List<RaycastHit2D>(16);
    private readonly List<Collider2D> overlaps = new List<Collider2D>(16);
    private readonly List<MotherNavEdge> launchOutput = new List<MotherNavEdge>(64);
    private readonly HashSet<int> grabbedTrunks = new HashSet<int>();
    private readonly List<GlideRelease> releases = new List<GlideRelease>(32);

    private static readonly Comparison<RaycastHit2D> ByFraction = (a, b) => a.fraction.CompareTo(b.fraction);

    public MotherNavGraph(MotherMoveProfile profile, MotherNavSettings settings)
    {
        this.profile = profile;
        this.settings = settings;
    }

    public MotherMoveProfile Profile => profile;

    #region Build

    /// <summary>Samples the loaded scenes' colliders into surface and climb nodes. Air edges come later.</summary>
    public void Build()
    {
        Build(Physics2D.defaultPhysicsScene,
            UnityEngine.Object.FindObjectsByType<Collider2D>(FindObjectsInactive.Exclude));
    }

    /// <summary>
    /// Builds from one scene's colliders, querying that scene's own physics. Lets editor tools check
    /// a scene opened as a preview scene without touching the scenes open in the editor.
    /// </summary>
    public void Build(Scene scene)
    {
        var colliders = new List<Collider2D>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Collider2D col in root.GetComponentsInChildren<Collider2D>())
            {
                if (col.gameObject.activeInHierarchy) colliders.Add(col);
            }
        }
        Build(scene.GetPhysicsScene2D(), colliders.ToArray());
    }

    private void Build(PhysicsScene2D physicsScene, Collider2D[] colliders)
    {
        physics = physicsScene;
        Stopwatch watch = Stopwatch.StartNew();
        Nodes.Clear();
        surfaceCells.Clear();
        climbCells.Clear();
        AirEdgesGenerated = 0;
        NodesWithAirEdges = 0;
        IsBuilt = false;

        settings.ApplyDefaultLayers();
        Dt = Time.fixedDeltaTime;
        Gravity = Physics2D.gravity.y;
        cosSlope = Mathf.Cos(profile.maxGroundAngle * Mathf.Deg2Rad);
        tanSlope = Mathf.Tan(profile.maxGroundAngle * Mathf.Deg2Rad);
        platformMask = settings.platformLayers.value;
        groundFilter = MakeFilter(settings.groundLayers.value, false);
        solidFilter = MakeFilter(settings.groundLayers.value & ~platformMask, false);
        climbFilter = MakeFilter(settings.climbableLayers.value, true);
        surfaceCellSize = Mathf.Max(1f, settings.surfaceSpacing * 2f);

        using (new QueryScope(true))
        {
            Physics2D.SyncTransforms();

            float minY = float.MaxValue;
            foreach (Collider2D col in colliders)
            {
                if (col.enabled && !col.isTrigger) minY = Mathf.Min(minY, col.bounds.min.y);
            }
            killY = (minY == float.MaxValue ? -1000f : minY) - 20f;

            BuildSurfaces(colliders);
            SurfaceCount = Nodes.Count;
            LinkSurfaces();
            BuildClimb(colliders);
            ClimbCount = Nodes.Count - SurfaceCount;
            LinkMounts();
        }

        IsBuilt = true;
        BuildMilliseconds = (float)watch.Elapsed.TotalMilliseconds;
    }

    private static ContactFilter2D MakeFilter(int mask, bool triggers)
    {
        var filter = new ContactFilter2D { useTriggers = triggers };
        filter.SetLayerMask(mask);
        return filter;
    }

    private bool IsGroundCollider(Collider2D col)
    {
        if (!col.enabled || col.isTrigger) return false;
        if ((settings.groundLayers.value & (1 << col.gameObject.layer)) == 0) return false;
        // Anything physics moves around would leave stale nodes behind.
        Rigidbody2D body = col.attachedRigidbody;
        return body == null || body.bodyType != RigidbodyType2D.Dynamic;
    }

    private bool IsPlatform(Collider2D col) => (platformMask & (1 << col.gameObject.layer)) != 0;

    private void BuildSurfaces(Collider2D[] colliders)
    {
        var group = new PhysicsShapeGroup2D();
        var vertices = new List<Vector2>();
        var outline = new List<Vector2>();

        foreach (Collider2D col in colliders)
        {
            if (!IsGroundCollider(col)) continue;

            col.GetShapes(group);
            Matrix4x4 toWorld = group.localToWorldMatrix;

            for (int s = 0; s < group.shapeCount; s++)
            {
                PhysicsShape2D shape = group.GetShape(s);
                vertices.Clear();
                group.GetShapeVertices(s, vertices);
                for (int i = 0; i < vertices.Count; i++) vertices[i] = toWorld.MultiplyPoint3x4(vertices[i]);

                switch (shape.shapeType)
                {
                    case PhysicsShapeType2D.Polygon:
                        AddOutline(col, vertices, true, shape.radius);
                        break;
                    case PhysicsShapeType2D.Edges:
                        AddOutline(col, vertices, false, shape.radius);
                        break;
                    case PhysicsShapeType2D.Circle:
                        CircleOutline(vertices[0], shape.radius, outline);
                        AddOutline(col, outline, true, 0f);
                        break;
                    case PhysicsShapeType2D.Capsule:
                        CapsuleOutline(vertices[0], vertices[1], shape.radius, outline);
                        AddOutline(col, outline, true, 0f);
                        break;
                }
            }
        }
    }

    /// <summary>Samples standing spots along every edge of an outline whose outside faces up.</summary>
    private void AddOutline(Collider2D col, List<Vector2> points, bool closed, float radius)
    {
        if (points.Count < 2) return;

        bool counterClockwise = !closed || SignedArea(points) >= 0f;
        int edgeCount = closed ? points.Count : points.Count - 1;

        for (int i = 0; i < edgeCount; i++)
        {
            Vector2 a = points[i];
            Vector2 b = points[(i + 1) % points.Count];
            Vector2 edge = b - a;
            float length = edge.magnitude;
            if (length < 1e-4f) continue;

            // Outward normal of a counter-clockwise outline is to the right of each edge.
            Vector2 normal = new Vector2(edge.y, -edge.x) / length;
            if (!counterClockwise) normal = -normal;
            // An open edge chain can be stood on from whichever side faces up.
            if (!closed && normal.y < 0f) normal = -normal;
            if (normal.y < cosSlope) continue;

            Vector2 offset = normal * radius;
            int samples = Mathf.Max(1, Mathf.CeilToInt(length / settings.surfaceSpacing));
            for (int k = 0; k <= samples; k++)
            {
                AddSurfaceCandidate(col, a + edge * (k / (float)samples) + offset);
            }
        }
    }

    private void AddSurfaceCandidate(Collider2D col, Vector2 onSurface)
    {
        Vector2 feet = onSurface + Vector2.up * SurfaceLift;

        // Two edges (or two colliders) sharing a corner: keep the spot already there.
        if (FindSurfaceNear(feet, settings.surfaceSpacing * 0.3f, null) >= 0) return;

        // Something right above the surface means the edge is inside this collider or under another.
        if (physics.OverlapPoint(feet + Vector2.up * OccupancyProbe, groundFilter, overlaps) > 0) return;

        // Room to stand. Branches overhead don't count: she passes through them.
        Vector2 clearance = profile.standClearance;
        Vector2 center = feet + Vector2.up * (StandLift + clearance.y * 0.5f);
        if (physics.OverlapBox(center, clearance, 0f, solidFilter, overlaps) > 0) return;

        var node = new MotherNavNode
        {
            index = Nodes.Count,
            kind = MotherNodeKind.Surface,
            feet = feet,
            pivot = feet + Vector2.up * profile.feetOffset,
            collider = col,
        };
        Nodes.Add(node);

        long key = CellKey(feet, surfaceCellSize);
        if (!surfaceCells.TryGetValue(key, out List<int> cell))
        {
            cell = new List<int>(4);
            surfaceCells[key] = cell;
        }
        cell.Add(node.index);
    }

    private void LinkSurfaces()
    {
        float linkRadius = settings.surfaceSpacing * 1.6f;
        var unions = new UnionFind(Nodes.Count);
        var near = new List<int>(16);

        for (int i = 0; i < Nodes.Count; i++)
        {
            MotherNavNode a = Nodes[i];
            near.Clear();
            GatherSurfaceNear(a.feet, linkRadius, near);

            foreach (int j in near)
            {
                if (j <= i) continue;
                MotherNavNode b = Nodes[j];
                Vector2 delta = b.feet - a.feet;
                float run = Mathf.Abs(delta.x);
                if (run < 0.05f) continue;

                float maxRise = a.collider == b.collider ? run * tanSlope + 0.05f : CrossColliderRise;
                if (Mathf.Abs(delta.y) > maxRise) continue;

                Vector2 raise = Vector2.up * 0.5f;
                if (physics.Linecast(a.feet + raise, b.feet + raise, solidFilter, hits) > 0) continue;

                Vector2 middle = (a.feet + b.feet) * 0.5f;
                bool supported = physics.OverlapPoint(middle + Vector2.down * 0.1f, groundFilter, overlaps) > 0
                                 || physics.Linecast(middle + Vector2.up * 0.4f, middle + Vector2.down * 0.6f,
                                     groundFilter, hits) > 0;
                if (!supported) continue;

                float cost = delta.magnitude / profile.runSpeed;
                a.edges.Add(new MotherNavEdge { to = j, cost = cost, kind = MotherMoveKind.Walk });
                b.edges.Add(new MotherNavEdge { to = i, cost = cost, kind = MotherMoveKind.Walk });
                unions.Union(i, j);
            }
        }

        foreach (MotherNavNode node in Nodes)
        {
            node.component = unions.Find(node.index);
            bool hasLeft = false, hasRight = false;
            foreach (MotherNavEdge edge in node.edges)
            {
                float dx = Nodes[edge.to].feet.x - node.feet.x;
                if (dx < 0f) hasLeft = true;
                else if (dx > 0f) hasRight = true;
            }
            node.leftEnd = !hasLeft;
            node.rightEnd = !hasRight;
        }
    }

    private void BuildClimb(Collider2D[] colliders)
    {
        if (settings.climbableLayers.value == 0) return;

        float spacing = settings.climbSpacing;
        var rejected = new HashSet<long>();
        int firstClimb = Nodes.Count;

        foreach (Collider2D col in colliders)
        {
            if (!col.enabled) continue;
            if ((settings.climbableLayers.value & (1 << col.gameObject.layer)) == 0) continue;

            Bounds bounds = col.bounds;
            int minX = Mathf.CeilToInt(bounds.min.x / spacing), maxX = Mathf.FloorToInt(bounds.max.x / spacing);
            int minY = Mathf.CeilToInt(bounds.min.y / spacing), maxY = Mathf.FloorToInt(bounds.max.y / spacing);

            for (int gx = minX; gx <= maxX; gx++)
            {
                for (int gy = minY; gy <= maxY; gy++)
                {
                    long key = GridKey(gx, gy);
                    if (climbCells.ContainsKey(key) || rejected.Contains(key)) continue;

                    Vector2 point = new Vector2(gx * spacing, gy * spacing);
                    bool grip = physics.OverlapPoint(point, climbFilter, overlaps) > 0
                                && physics.OverlapPoint(point, solidFilter, overlaps) == 0;
                    if (!grip)
                    {
                        rejected.Add(key);
                        continue;
                    }

                    var node = new MotherNavNode
                    {
                        index = Nodes.Count,
                        kind = MotherNodeKind.Climb,
                        pivot = point,
                        feet = point + Vector2.down * profile.feetOffset,
                        gridX = gx,
                        gridY = gy,
                    };
                    climbCells[key] = node.index;
                    Nodes.Add(node);
                }
            }
        }

        bool diagonal = profile.sideClimbAngle >= 45f - 0.01f;
        var unions = new UnionFind(Nodes.Count);

        for (int i = firstClimb; i < Nodes.Count; i++)
        {
            MotherNavNode node = Nodes[i];
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx != 0 && !diagonal) continue;
                if (!climbCells.TryGetValue(GridKey(node.gridX + dx, node.gridY + 1), out int up)) continue;

                if (dx != 0)
                {
                    Vector2 middle = (node.pivot + Nodes[up].pivot) * 0.5f;
                    if (physics.OverlapPoint(middle, climbFilter, overlaps) == 0) continue;
                }

                float cost = Vector2.Distance(node.pivot, Nodes[up].pivot) / profile.climbSpeed;
                node.edges.Add(new MotherNavEdge { to = up, cost = cost, kind = MotherMoveKind.Climb });
                unions.Union(i, up);
            }

            bool left = climbCells.TryGetValue(GridKey(node.gridX - 1, node.gridY), out int leftIndex);
            bool right = climbCells.TryGetValue(GridKey(node.gridX + 1, node.gridY), out _);
            node.leftEnd = !left;
            node.rightEnd = !right;
            if (left) unions.Union(i, leftIndex);
        }

        for (int i = firstClimb; i < Nodes.Count; i++)
        {
            Nodes[i].component = unions.Find(i);
        }
    }

    /// <summary>Lets her grab a trunk that is within reach of a spot she stands on.</summary>
    private void LinkMounts()
    {
        for (int i = 0; i < SurfaceCount; i++)
        {
            MotherNavNode node = Nodes[i];
            int grip = ClimbNodeNear(node.pivot, profile.climbReach);
            if (grip < 0) continue;

            float cost = settings.mountCost + Vector2.Distance(node.pivot, Nodes[grip].pivot) / profile.climbSpeed;
            node.edges.Add(new MotherNavEdge { to = grip, cost = cost, kind = MotherMoveKind.Mount });
        }
    }

    #endregion

    #region Lookups

    private static long GridKey(int x, int y) => ((long)x << 32) ^ (uint)y;

    private static long CellKey(Vector2 point, float size) =>
        GridKey(Mathf.FloorToInt(point.x / size), Mathf.FloorToInt(point.y / size));

    /// <summary>Nearest surface node to a feet position within a radius, or -1. Prefers one on the given collider.</summary>
    public int FindSurfaceNear(Vector2 feet, float radius, Collider2D prefer)
    {
        int best = -1, bestPreferred = -1;
        float bestDistance = radius * radius, bestPreferredDistance = radius * radius;
        int cx = Mathf.FloorToInt(feet.x / surfaceCellSize), cy = Mathf.FloorToInt(feet.y / surfaceCellSize);
        int reach = Mathf.CeilToInt(radius / surfaceCellSize);

        for (int x = cx - reach; x <= cx + reach; x++)
        {
            for (int y = cy - reach; y <= cy + reach; y++)
            {
                if (!surfaceCells.TryGetValue(GridKey(x, y), out List<int> cell)) continue;
                foreach (int index in cell)
                {
                    float distance = (Nodes[index].feet - feet).sqrMagnitude;
                    if (distance <= bestDistance)
                    {
                        bestDistance = distance;
                        best = index;
                    }
                    if (prefer != null && Nodes[index].collider == prefer && distance <= bestPreferredDistance)
                    {
                        bestPreferredDistance = distance;
                        bestPreferred = index;
                    }
                }
            }
        }
        return bestPreferred >= 0 ? bestPreferred : best;
    }

    private void GatherSurfaceNear(Vector2 feet, float radius, List<int> output)
    {
        int cx = Mathf.FloorToInt(feet.x / surfaceCellSize), cy = Mathf.FloorToInt(feet.y / surfaceCellSize);
        int reach = Mathf.CeilToInt(radius / surfaceCellSize);
        float radiusSqr = radius * radius;
        for (int x = cx - reach; x <= cx + reach; x++)
        {
            for (int y = cy - reach; y <= cy + reach; y++)
            {
                if (!surfaceCells.TryGetValue(GridKey(x, y), out List<int> cell)) continue;
                foreach (int index in cell)
                {
                    if ((Nodes[index].feet - feet).sqrMagnitude <= radiusSqr) output.Add(index);
                }
            }
        }
    }

    /// <summary>Nearest grip point to a pivot position within a distance, or -1.</summary>
    public int ClimbNodeNear(Vector2 pivot, float maxDistance)
    {
        float spacing = settings.climbSpacing;
        int cx = Mathf.RoundToInt(pivot.x / spacing), cy = Mathf.RoundToInt(pivot.y / spacing);
        int reach = Mathf.CeilToInt(maxDistance / spacing);
        int best = -1;
        float bestDistance = maxDistance * maxDistance;

        for (int x = cx - reach; x <= cx + reach; x++)
        {
            for (int y = cy - reach; y <= cy + reach; y++)
            {
                if (!climbCells.TryGetValue(GridKey(x, y), out int index)) continue;
                float distance = (Nodes[index].pivot - pivot).sqrMagnitude;
                if (distance <= bestDistance)
                {
                    bestDistance = distance;
                    best = index;
                }
            }
        }
        return best;
    }

    /// <summary>True when a straight climb from one pivot to another stays on the trunk the whole way.</summary>
    public bool ClimbLineClear(Vector2 from, Vector2 to)
    {
        float length = Vector2.Distance(from, to);
        int samples = Mathf.CeilToInt(length / (settings.climbSpacing * 0.5f));
        for (int i = 1; i < samples; i++)
        {
            Vector2 point = Vector2.Lerp(from, to, i / (float)samples);
            if (physics.OverlapPoint(point, climbFilter, overlaps) == 0) return false;
            if (physics.OverlapPoint(point, solidFilter, overlaps) > 0) return false;
        }
        return true;
    }

    /// <summary>Surface nodes she could stop at for a target point placed on a branch.</summary>
    public void GoalNodesNear(Vector2 point, float radius, List<int> output)
    {
        output.Clear();
        GatherSurfaceNear(point, radius, output);
        if (output.Count > 0) return;

        int nearest = FindSurfaceNear(point, radius * 4f, null);
        if (nearest >= 0) output.Add(nearest);
    }

    /// <summary>Every standing spot on one collider (one branch).</summary>
    public void GoalNodesOn(Collider2D collider, List<int> output)
    {
        output.Clear();
        for (int i = 0; i < SurfaceCount; i++)
        {
            if (Nodes[i].collider == collider) output.Add(i);
        }
    }

    #endregion

    #region Air

    private struct AirState
    {
        public Vector2 feet;
        public Vector2 velocity;
        public bool gliding;
        public bool everGlided;
    }

    private struct GlideRelease
    {
        public int step;
        public AirState state;
        public float peakY;
    }

    /// <summary>
    /// One physics step of the player's air movement (PlayerMoveManager.FallingLogic, Glide and
    /// AirMovement, then gravity and integration), so her arcs match the player's.
    /// </summary>
    private MotherAirMode Step(ref AirState s, float inputX, bool holdGlide, float facing)
    {
        // A held glide starts once she is coming down; letting go ends it.
        if (!s.gliding && holdGlide && profile.canGlide && s.velocity.y < 0f) s.gliding = true;
        if (s.gliding && !holdGlide) s.gliding = false;

        float gravityScale;
        if (s.gliding)
        {
            gravityScale = profile.glideGravityScale;
            if (s.velocity.y < 0f)
            {
                s.everGlided = true;
                float angle = profile.glideAngle * Mathf.Deg2Rad;
                Vector2 target = new Vector2(Mathf.Sin(angle) * facing, -Mathf.Cos(angle)) * profile.maxGlideSpeed;
                float speedFraction = Mathf.Clamp01(s.velocity.magnitude / profile.maxGlideSpeed);
                float rate = Mathf.Lerp(profile.glideMigrationMinRate, profile.energyShiftSpeed, speedFraction);
                s.velocity = Vector2.Lerp(s.velocity, target, 1f - Mathf.Exp(-rate * Dt));
            }
            else
            {
                // Rising ends the glide until she comes down again, as it does for the player.
                s.gliding = false;
            }
        }
        else
        {
            gravityScale = s.velocity.y < 0f ? profile.fallGravityScale : profile.riseGravityScale;
            s.velocity.x = AirControl(s.velocity.x, inputX);
        }

        s.velocity.y += Gravity * gravityScale * Dt;
        s.feet += s.velocity * Dt;

        if (holdGlide && s.everGlided) return MotherAirMode.Glide;
        return s.velocity.y > 0f ? MotherAirMode.Rise : MotherAirMode.Fall;
    }

    /// <summary>The player's AirMovement: eases sideways speed toward the stick.</summary>
    private float AirControl(float vx, float inputX)
    {
        bool hasInput = Mathf.Abs(inputX) > 0.01f;
        bool pushingAgainst = hasInput && Mathf.Abs(vx) > 0.01f && Mathf.Sign(inputX) != Mathf.Sign(vx);

        float target, rate;
        if (pushingAgainst)
        {
            target = inputX * profile.airMoveSpeed;
            rate = profile.airTurnAcceleration;
        }
        else if (Mathf.Abs(vx) > profile.airMoveSpeed)
        {
            target = Mathf.Sign(vx) * profile.airMoveSpeed;
            rate = profile.airOverspeedDeceleration;
        }
        else if (!hasInput)
        {
            target = 0f;
            rate = profile.airReleaseDeceleration;
        }
        else
        {
            target = inputX * profile.airMoveSpeed;
            rate = profile.airAcceleration;
        }
        return Mathf.MoveTowards(vx, target, rate * Dt);
    }

    /// <summary>
    /// Re-simulates an air move. Fills her pivot position after every step (the first entry is the
    /// takeoff) and the movement mode of each step. No collision checks: the planner already did them.
    /// </summary>
    public void Replay(in MotherAirLaunch launch, List<Vector2> pivots, List<MotherAirMode> modes)
    {
        pivots.Clear();
        modes.Clear();
        var state = new AirState { feet = launch.startFeet, velocity = launch.velocity };
        Vector2 lift = Vector2.up * profile.feetOffset;
        pivots.Add(state.feet + lift);

        for (int step = 0; step < launch.steps; step++)
        {
            bool released = launch.releaseStep >= 0 && step >= launch.releaseStep;
            bool hold = launch.holdGlide && !released;
            float input = released ? launch.releaseInputX : launch.inputX;
            modes.Add(Step(ref state, input, hold, launch.facing));
            pivots.Add(state.feet + lift);
        }
    }

    /// <summary>The jumps, falls, leaps and glides out of a node, worked out on first request.</summary>
    public List<MotherNavEdge> GetAirEdges(int index)
    {
        MotherNavNode node = Nodes[index];
        if (node.airEdges != null) return node.airEdges;

        launchOutput.Clear();
        using (new QueryScope(true))
        {
            if (node.kind == MotherNodeKind.Surface) LaunchFromSurface(node);
            else LaunchFromTrunk(node);
        }

        node.airEdges = KeepCheapestPerTarget(launchOutput);
        AirEdgesGenerated += node.airEdges.Count;
        NodesWithAirEdges++;
        return node.airEdges;
    }

    private void LaunchFromSurface(MotherNavNode node)
    {
        Vector2 feet = node.feet;
        float jump = profile.jumpVelocity;

        // Straight up: onto a branch overhead, or a trunk above.
        Launch(node.index, MotherMoveKind.Jump, feet, new Vector2(0f, jump), 0f, false);

        for (int side = -1; side <= 1; side += 2)
        {
            bool atEnd = side < 0 ? node.leftEnd : node.rightEnd;

            if (!atEnd)
            {
                // Mid-run hops up onto something low overhead.
                Launch(node.index, MotherMoveKind.Jump, feet, new Vector2(side * 6f, jump), side * 0.6f, false);
                continue;
            }

            // The last point of the run: running jumps, walking off, and glides.
            foreach (float speed in new[] { 4f, 8f, profile.runSpeed })
            {
                Launch(node.index, MotherMoveKind.Jump, feet, new Vector2(side * speed, jump),
                    side * Mathf.Min(1f, speed / profile.airMoveSpeed), false);
            }
            foreach (float speed in new[] { profile.runSpeed, 6f, 2.5f })
            {
                Launch(node.index, MotherMoveKind.WalkOff, feet, new Vector2(side * speed, 0f),
                    side * Mathf.Min(1f, speed / profile.airMoveSpeed), false);
            }

            if (profile.canGlide)
            {
                Launch(node.index, MotherMoveKind.Jump, feet, new Vector2(side * profile.runSpeed, jump), side, true);
                Launch(node.index, MotherMoveKind.WalkOff, feet, new Vector2(side * profile.runSpeed, 0f), side, true);
            }
        }
    }

    private void LaunchFromTrunk(MotherNavNode node)
    {
        // Letting go is how she comes down a trunk, and how she steps onto a branch beside it.
        Launch(node.index, MotherMoveKind.Drop, node.feet, Vector2.zero, 0f, false);

        for (int side = -1; side <= 1; side += 2)
        {
            bool atEdge = side < 0 ? node.leftEnd : node.rightEnd;
            if (!atEdge) continue;

            Launch(node.index, MotherMoveKind.Drop, node.feet, Vector2.zero, side * 0.3f, false);

            Vector2 leap = new Vector2(side * profile.LeapSpeed, profile.leapVelocity);
            Launch(node.index, MotherMoveKind.Leap, node.feet, leap, side, false);
            if (profile.canGlide) Launch(node.index, MotherMoveKind.Leap, node.feet, leap, side, true);
        }
    }

    /// <summary>
    /// Simulates one takeoff and adds an edge for where it touches down and for every new trunk it
    /// passes that she could grab. A glide also tries letting go at regular points along the way.
    /// </summary>
    private void Launch(int origin, MotherMoveKind kind, Vector2 startFeet, Vector2 velocity, float inputX, bool glide)
    {
        // Takeoff from inside solid ground (a trunk grip below the ground line) is not a takeoff.
        if (physics.OverlapPoint(startFeet + Vector2.up * 0.05f, solidFilter, overlaps) > 0) return;

        float facing = inputX != 0f ? Mathf.Sign(inputX) : velocity.x != 0f ? Mathf.Sign(velocity.x) : 1f;
        var launch = new MotherAirLaunch
        {
            startFeet = startFeet,
            velocity = velocity,
            inputX = inputX,
            facing = facing,
            holdGlide = glide && profile.canGlide,
            releaseStep = -1,
            releaseInputX = facing,
        };

        grabbedTrunks.Clear();
        if (origin >= 0 && Nodes[origin].kind == MotherNodeKind.Climb) grabbedTrunks.Add(Nodes[origin].component);

        releases.Clear();
        var state = new AirState { feet = startFeet, velocity = velocity };
        Fly(origin, kind, launch, state, 0, startFeet.y, launch.holdGlide, recordReleases: launch.holdGlide);

        if (releases.Count == 0) return;

        // Copy: Fly below must not add to the list it is reading.
        GlideRelease[] points = releases.ToArray();
        foreach (GlideRelease release in points)
        {
            MotherAirLaunch released = launch;
            released.releaseStep = release.step;
            Fly(origin, kind, released, release.state, release.step, release.peakY, false, recordReleases: false);
        }
    }

    private void Fly(int origin, MotherMoveKind kind, MotherAirLaunch launch, AirState state, int firstStep,
        float peakY, bool holdGlide, bool recordReleases)
    {
        MotherNavNode originNode = origin >= 0 ? Nodes[origin] : null;
        bool fromSurface = originNode != null && originNode.kind == MotherNodeKind.Surface;
        int maxSteps = Mathf.CeilToInt(settings.maxAirTime / Dt);
        int releaseEvery = Mathf.Max(1, Mathf.RoundToInt(settings.glideReleaseInterval / Dt));
        int glideStart = -1;
        float input = launch.releaseStep >= 0 ? launch.releaseInputX : launch.inputX;

        for (int step = firstStep; step < maxSteps; step++)
        {
            if (recordReleases && glideStart >= 0 && step > glideStart
                && (step - glideStart) % releaseEvery == 0 && releases.Count < settings.maxGlideReleases)
            {
                releases.Add(new GlideRelease { step = step, state = state, peakY = peakY });
            }

            Vector2 from = state.feet;
            Step(ref state, input, holdGlide, launch.facing);
            if (state.gliding && glideStart < 0) glideStart = step + 1;
            peakY = Mathf.Max(peakY, state.feet.y);
            int stepsTaken = step + 1;

            StepOutcome outcome = CheckStep(from, state.feet, state.gliding, out RaycastHit2D landing);
            if (outcome == StepOutcome.Landed)
            {
                // Walking off the tip of a branch can clip its own end on the first steps.
                if (fromSurface && landing.collider == originNode.collider && stepsTaken * Dt < OwnSurfaceGraceTime)
                {
                    continue;
                }
                AddLanding(origin, kind, launch, stepsTaken, landing, peakY, state.everGlided);
                return;
            }
            if (outcome == StepOutcome.Blocked) return;
            if (state.feet.y < killY) return;

            if (stepsTaken * Dt >= MinGrabTime) TryGrab(origin, kind, launch, stepsTaken, state);
        }
    }

    private enum StepOutcome { Continue, Landed, Blocked }

    /// <summary>
    /// Checks one step of flight: feet touching down on something walkable, or the body hitting a
    /// wall or ceiling. Branches only count when coming down onto them, and not while gliding.
    /// </summary>
    private StepOutcome CheckStep(Vector2 from, Vector2 to, bool gliding, out RaycastHit2D landing)
    {
        landing = default;

        if (to.y < from.y)
        {
            ContactFilter2D filter = gliding ? solidFilter : groundFilter;
            int count = physics.Linecast(from, to, filter, hits);
            if (count > 1) hits.Sort(ByFraction);
            for (int i = 0; i < count; i++)
            {
                RaycastHit2D hit = hits[i];
                if (hit.normal.y >= cosSlope)
                {
                    landing = hit;
                    return StepOutcome.Landed;
                }
                // The side or underside of a one-way branch lets her through.
                if (!IsPlatform(hit.collider)) return StepOutcome.Blocked;
            }
        }
        else
        {
            int count = physics.Linecast(from, to, solidFilter, hits);
            for (int i = 0; i < count; i++)
            {
                if (hits[i].normal.y < cosSlope) return StepOutcome.Blocked;
            }
        }

        // Body against walls and ceilings. Floor-facing contacts are left to the feet check.
        Vector2 bodyLift = Vector2.up * (BodyLift + profile.airBodySize.y * 0.5f);
        Vector2 delta = to - from;
        float distance = delta.magnitude;
        if (distance > 1e-5f)
        {
            int count = physics.BoxCast(from + bodyLift, profile.airBodySize, 0f, delta / distance,
                distance, solidFilter, hits);
            for (int i = 0; i < count; i++)
            {
                if (hits[i].normal.y < cosSlope) return StepOutcome.Blocked;
            }
        }

        return StepOutcome.Continue;
    }

    private void AddLanding(int origin, MotherMoveKind kind, MotherAirLaunch launch, int steps,
        RaycastHit2D landing, float peakY, bool glided)
    {
        int target = FindSurfaceNear(landing.point + Vector2.up * SurfaceLift, LandSnapRadius, landing.collider);
        if (target < 0) return;
        if (origin >= 0)
        {
            MotherNavNode originNode = Nodes[origin];
            if (target == origin) return;
            if (originNode.kind == MotherNodeKind.Surface && Nodes[target].component == originNode.component) return;
        }

        launch.steps = steps;
        launch.glides = glided;
        launch.endsInGrab = false;

        float cost = steps * Dt + LandTime + KindCost(kind);
        if (glided) cost += settings.glideCost;
        else
        {
            float drop = peakY - Nodes[target].feet.y;
            if (drop > settings.safeFallHeight) cost += (drop - settings.safeFallHeight) * settings.fallCostPerUnit;
        }

        launchOutput.Add(new MotherNavEdge { to = target, cost = cost, kind = kind, air = launch });
    }

    private void TryGrab(int origin, MotherMoveKind kind, MotherAirLaunch launch, int steps, AirState state)
    {
        Vector2 pivot = state.feet + Vector2.up * profile.feetOffset;
        int grip = ClimbNodeNear(pivot, settings.climbSpacing * 0.75f);
        if (grip < 0) return;

        int trunk = Nodes[grip].component;
        if (!grabbedTrunks.Add(trunk)) return;

        launch.steps = steps;
        launch.glides = state.everGlided;
        launch.endsInGrab = true;

        float cost = steps * Dt + KindCost(kind) + settings.grabCost;
        if (state.everGlided) cost += settings.glideCost;
        launchOutput.Add(new MotherNavEdge { to = grip, cost = cost, kind = kind, air = launch });
    }

    private float KindCost(MotherMoveKind kind) => kind switch
    {
        MotherMoveKind.Jump => settings.jumpCost,
        MotherMoveKind.Leap => settings.leapCost,
        _ => 0f,
    };

    private static List<MotherNavEdge> KeepCheapestPerTarget(List<MotherNavEdge> edges)
    {
        var best = new Dictionary<int, MotherNavEdge>(edges.Count);
        foreach (MotherNavEdge edge in edges)
        {
            if (!best.TryGetValue(edge.to, out MotherNavEdge current) || edge.cost < current.cost) best[edge.to] = edge;
        }
        return new List<MotherNavEdge>(best.Values);
    }

    /// <summary>
    /// A fall from wherever she is now (after a cutscene leaves her in the air, say), as an edge
    /// to the surface or trunk it ends on. False if it ends nowhere.
    /// </summary>
    public bool TryFallFrom(Vector2 pivot, out MotherNavEdge edge)
    {
        edge = default;
        launchOutput.Clear();
        using (new QueryScope(true))
        {
            Launch(-1, MotherMoveKind.Drop, pivot + Vector2.down * profile.feetOffset, Vector2.zero, 0f, false);
        }

        bool found = false;
        foreach (MotherNavEdge candidate in launchOutput)
        {
            // The first thing she meets on the way down is where the fall ends.
            if (!found || candidate.air.steps < edge.air.steps)
            {
                edge = candidate;
                found = true;
            }
        }
        return found;
    }

    #endregion

    #region Search

    private float[] gScore;
    private int[] parent;
    private MotherNavEdge[] parentEdge;
    private int[] seenStamp;
    private int[] closedStamp;
    private int searchStamp;
    private readonly MinHeap open = new MinHeap();
    private bool[] goalMask;

    /// <summary>
    /// Finds the cheapest route from a node to any of the goal nodes, spreading the work over
    /// frames so planning never stalls the game. If no goal can be reached, returns the route to
    /// the reached node closest to <paramref name="goalPoint"/>, with reachedGoal false.
    /// </summary>
    public async UniTask<MotherRoute> FindRouteAsync(int start, List<int> goals, Vector2 goalPoint,
        float frameBudgetMilliseconds, CancellationToken cancellationToken)
    {
        var search = new SearchRun(this, start, goals, goalPoint);
        Stopwatch frame = Stopwatch.StartNew();
        while (!search.Done)
        {
            search.Advance(64);
            if (!search.Done && frame.Elapsed.TotalMilliseconds > frameBudgetMilliseconds)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                frame.Restart();
            }
        }
        return search.Result();
    }

    /// <summary>The same search, finished in one go. For editor tools and tests.</summary>
    public MotherRoute FindRoute(int start, List<int> goals, Vector2 goalPoint)
    {
        var search = new SearchRun(this, start, goals, goalPoint);
        while (!search.Done) search.Advance(int.MaxValue);
        return search.Result();
    }

    private void PrepareSearch()
    {
        int count = Nodes.Count;
        if (gScore == null || gScore.Length != count)
        {
            gScore = new float[count];
            parent = new int[count];
            parentEdge = new MotherNavEdge[count];
            seenStamp = new int[count];
            closedStamp = new int[count];
            goalMask = new bool[count];
            searchStamp = 0;
        }
        searchStamp++;
        open.Clear();
    }

    private sealed class SearchRun
    {
        private readonly MotherNavGraph graph;
        private readonly int start;
        private readonly List<int> goals;
        private readonly Vector2 goalPoint;
        private readonly Stopwatch watch = Stopwatch.StartNew();
        private int found = -1;
        private int closest;
        private float closestDistance;
        private int expanded;

        public bool Done { get; private set; }

        public SearchRun(MotherNavGraph graph, int start, List<int> goals, Vector2 goalPoint)
        {
            this.graph = graph;
            this.start = start;
            this.goals = goals;
            this.goalPoint = goalPoint;

            graph.PrepareSearch();
            foreach (int goal in goals) graph.goalMask[goal] = true;

            closest = start;
            if (start < 0 || goals.Count == 0)
            {
                Done = true;
                return;
            }

            int stamp = graph.searchStamp;
            graph.seenStamp[start] = stamp;
            graph.gScore[start] = 0f;
            graph.parent[start] = -1;
            graph.open.Push(start, Heuristic(start));
            closestDistance = Vector2.Distance(graph.Nodes[start].pivot, goalPoint);
        }

        private float Heuristic(int node) =>
            Vector2.Distance(graph.Nodes[node].pivot, goalPoint) / graph.settings.heuristicSpeed;

        public void Advance(int maxExpansions)
        {
            int stamp = graph.searchStamp;
            for (int n = 0; n < maxExpansions; n++)
            {
                if (graph.open.Count == 0 || expanded >= graph.settings.maxSearchNodes)
                {
                    Done = true;
                    return;
                }

                int current = graph.open.Pop();
                if (graph.closedStamp[current] == stamp) continue;
                graph.closedStamp[current] = stamp;
                expanded++;

                if (graph.goalMask[current])
                {
                    found = current;
                    Done = true;
                    return;
                }

                float distance = Vector2.Distance(graph.Nodes[current].pivot, goalPoint);
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = current;
                }

                Relax(current, graph.Nodes[current].edges, stamp);
                Relax(current, graph.GetAirEdges(current), stamp);
            }
        }

        private void Relax(int current, List<MotherNavEdge> edges, int stamp)
        {
            float baseCost = graph.gScore[current];
            foreach (MotherNavEdge edge in edges)
            {
                int next = edge.to;
                if (graph.closedStamp[next] == stamp) continue;
                float cost = baseCost + edge.cost;
                if (graph.seenStamp[next] == stamp && cost >= graph.gScore[next]) continue;

                graph.seenStamp[next] = stamp;
                graph.gScore[next] = cost;
                graph.parent[next] = current;
                graph.parentEdge[next] = edge;
                graph.open.Push(next, cost + Heuristic(next));
            }
        }

        public MotherRoute Result()
        {
            foreach (int goal in goals) graph.goalMask[goal] = false;

            var route = new MotherRoute
            {
                reachedGoal = found >= 0,
                expanded = expanded,
                searchMilliseconds = (float)watch.Elapsed.TotalMilliseconds,
            };
            if (start < 0) return route;

            int end = found >= 0 ? found : closest;
            route.Cost = end == start ? 0f : graph.gScore[end];
            for (int node = end; node != start; node = graph.parent[node])
            {
                route.nodes.Add(node);
                route.edges.Add(graph.parentEdge[node]);
            }
            route.nodes.Add(start);
            route.nodes.Reverse();
            route.edges.Reverse();
            return route;
        }
    }

    /// <summary>
    /// Every node reachable from a start node, working out every air edge on the way. Used by the
    /// reachability check; heavy on big levels, so not for use during play.
    /// </summary>
    public bool[] Flood(int start)
    {
        var reached = new bool[Nodes.Count];
        if (start < 0) return reached;

        var queue = new Queue<int>();
        reached[start] = true;
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            int current = queue.Dequeue();
            Visit(Nodes[current].edges);
            Visit(GetAirEdges(current));
        }
        return reached;

        void Visit(List<MotherNavEdge> edges)
        {
            foreach (MotherNavEdge edge in edges)
            {
                if (reached[edge.to]) continue;
                reached[edge.to] = true;
                queue.Enqueue(edge.to);
            }
        }
    }

    /// <summary>Works out air edges for every node, a few milliseconds per frame, so later searches are instant.</summary>
    public async UniTask WarmUpAsync(float frameBudgetMilliseconds, CancellationToken cancellationToken)
    {
        Stopwatch frame = Stopwatch.StartNew();
        for (int i = 0; i < Nodes.Count; i++)
        {
            GetAirEdges(i);
            if (frame.Elapsed.TotalMilliseconds > frameBudgetMilliseconds)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                frame.Restart();
            }
        }
    }

    #endregion

    #region Helpers

    private static float SignedArea(List<Vector2> points)
    {
        float area = 0f;
        for (int i = 0; i < points.Count; i++)
        {
            Vector2 a = points[i], b = points[(i + 1) % points.Count];
            area += a.x * b.y - b.x * a.y;
        }
        return area * 0.5f;
    }

    private static void CircleOutline(Vector2 center, float radius, List<Vector2> output)
    {
        output.Clear();
        const int Segments = 16;
        for (int i = 0; i < Segments; i++)
        {
            float angle = i * Mathf.PI * 2f / Segments;
            output.Add(center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
        }
    }

    /// <summary>Counter-clockwise outline of a capsule: two half circles joined by straight sides.</summary>
    private static void CapsuleOutline(Vector2 a, Vector2 b, float radius, List<Vector2> output)
    {
        output.Clear();
        const int Segments = 8;
        Vector2 axis = b - a;
        float baseAngle = axis.sqrMagnitude > 1e-8f ? Mathf.Atan2(axis.y, axis.x) : 0f;
        for (int i = 0; i <= Segments; i++)
        {
            float angle = baseAngle - Mathf.PI * 0.5f + i * Mathf.PI / Segments;
            output.Add(b + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
        }
        for (int i = 0; i <= Segments; i++)
        {
            float angle = baseAngle + Mathf.PI * 0.5f + i * Mathf.PI / Segments;
            output.Add(a + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
        }
    }

    /// <summary>
    /// Physics queries that start inside a collider ignore it while this is open, so a flight step
    /// that begins inside a branch (climbing passes through them) does not count it as a landing.
    /// </summary>
    private readonly struct QueryScope : IDisposable
    {
        private readonly bool previous;

        public QueryScope(bool _)
        {
            previous = Physics2D.queriesStartInColliders;
            Physics2D.queriesStartInColliders = false;
        }

        public void Dispose() => Physics2D.queriesStartInColliders = previous;
    }

    private sealed class UnionFind
    {
        private readonly int[] parents;

        public UnionFind(int count)
        {
            parents = new int[count];
            for (int i = 0; i < count; i++) parents[i] = i;
        }

        public int Find(int x)
        {
            while (parents[x] != x)
            {
                parents[x] = parents[parents[x]];
                x = parents[x];
            }
            return x;
        }

        public void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b) parents[b] = a;
        }
    }

    private sealed class MinHeap
    {
        private readonly List<(float priority, int node)> items = new List<(float, int)>(1024);

        public int Count => items.Count;

        public void Clear() => items.Clear();

        public void Push(int node, float priority)
        {
            items.Add((priority, node));
            int i = items.Count - 1;
            while (i > 0)
            {
                int up = (i - 1) / 2;
                if (items[up].priority <= items[i].priority) break;
                (items[up], items[i]) = (items[i], items[up]);
                i = up;
            }
        }

        public int Pop()
        {
            int top = items[0].node;
            int last = items.Count - 1;
            items[0] = items[last];
            items.RemoveAt(last);

            int i = 0;
            while (true)
            {
                int left = i * 2 + 1, right = left + 1, smallest = i;
                if (left < items.Count && items[left].priority < items[smallest].priority) smallest = left;
                if (right < items.Count && items[right].priority < items[smallest].priority) smallest = right;
                if (smallest == i) break;
                (items[smallest], items[i]) = (items[i], items[smallest]);
                i = smallest;
            }
            return top;
        }
    }

    #endregion
}
