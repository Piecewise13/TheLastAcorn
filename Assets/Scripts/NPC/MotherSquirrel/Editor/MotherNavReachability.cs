using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Checks that the mother squirrel can get to every branch. For a scene it builds her level graph,
/// follows every move she can make from where she starts (her own position, or the player's in a
/// scene without her), and lists any branch (collider on her platform layers) she cannot reach.
/// <list type="bullet">
/// <item>Tools > The Last Acorn > Mother Squirrel > Check Branch Reachability: the active scene.
/// Works in Play mode too, where it sees runtime changes such as barriers that start switched off.</item>
/// <item>... > Check All Build Scenes: every scene in the build. Scenes that aren't open are loaded as
/// preview scenes with their own physics, so the scenes open in the editor are never touched.</item>
/// </list>
/// </summary>
public static class MotherNavReachability
{
    [MenuItem("Tools/The Last Acorn/Mother Squirrel/Check Branch Reachability")]
    private static void CheckActiveScene()
    {
        string report = Run(SceneManager.GetActiveScene(), out int unreachable);
        Log(report, unreachable);
    }

    [MenuItem("Tools/The Last Acorn/Mother Squirrel/Check All Build Scenes")]
    private static void CheckBuildScenes()
    {
        string report = RunBuildScenes(out int unreachable);
        Log(report, unreachable);
    }

    private static void Log(string report, int unreachable)
    {
        if (unreachable == 0) Debug.Log(report);
        else Debug.LogWarning(report);
    }

    /// <summary>Checks every enabled scene in the build. <paramref name="unreachable"/> totals the misses.</summary>
    public static string RunBuildScenes(out int unreachable)
    {
        unreachable = 0;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "Check All Build Scenes runs in Edit mode only.";

        var report = new StringBuilder();
        foreach (EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes)
        {
            if (!buildScene.enabled) continue;

            Scene open = SceneManager.GetSceneByPath(buildScene.path);
            bool preview = !open.IsValid() || !open.isLoaded;
            Scene scene = preview ? EditorSceneManager.OpenPreviewScene(buildScene.path) : open;
            try
            {
                report.Append(Run(scene, out int missing));
                if (missing > 0) unreachable += missing;
            }
            finally
            {
                if (preview) EditorSceneManager.ClosePreviewScene(scene);
            }
        }
        return report.ToString();
    }

    /// <summary>Checks one scene and returns the report. <paramref name="unreachable"/> counts branches she can't reach.</summary>
    public static string Run(Scene scene, out int unreachable)
    {
        unreachable = 0;
        var report = new StringBuilder();
        string sceneName = System.IO.Path.GetFileNameWithoutExtension(scene.path);

        MotherSquirrelMover mover = FindInScene<MotherSquirrelMover>(scene);
        MotherMoveProfile profile = mover != null ? mover.Movement : new MotherMoveProfile();
        MotherNavSettings settings = mover != null ? mover.Navigation : new MotherNavSettings();
        settings.ApplyDefaultLayers();

        var graph = new MotherNavGraph(profile, settings);
        graph.Build(scene);

        List<Collider2D> branches = new List<Collider2D>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Collider2D col in root.GetComponentsInChildren<Collider2D>())
            {
                if (col.isActiveAndEnabled && !col.isTrigger && IsBranch(col, settings)) branches.Add(col);
            }
        }

        // Where she starts: herself, or the player when she isn't in the scene.
        var starts = new List<(Vector2 pivot, string name)>();
        if (mover != null) starts.Add((mover.transform.position, mover.name));
        Player.PlayerMoveManager player = FindInScene<Player.PlayerMoveManager>(scene);
        if (player != null) starts.Add(((Vector2)player.transform.position + Vector2.up * (profile.feetOffset - 1.4f), "the player"));
        if (starts.Count == 0)
        {
            return $"[Mother Squirrel] {sceneName}: {branches.Count} branches, but no mother squirrel or player to start from.\n";
        }

        int start = -1;
        string startName = null;
        foreach ((Vector2 pivot, string name) in starts)
        {
            start = Locate(graph, profile, settings, pivot);
            startName = name;
            if (start >= 0) break;
        }
        if (start < 0)
        {
            unreachable = branches.Count;
            return $"[Mother Squirrel] {sceneName}: couldn't place a start on the graph.\n";
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        bool[] reached = graph.Flood(start);
        float floodSeconds = (float)watch.Elapsed.TotalSeconds;

        var reachedBranches = new HashSet<Collider2D>();
        var standableBranches = new HashSet<Collider2D>();
        for (int i = 0; i < graph.SurfaceCount; i++)
        {
            Collider2D col = graph.Nodes[i].collider;
            if (!IsBranch(col, settings)) continue;
            standableBranches.Add(col);
            if (reached[i]) reachedBranches.Add(col);
        }

        var missing = new List<string>();
        var skipped = new List<string>();
        var shared = new List<string>();
        foreach (Collider2D col in branches)
        {
            if (reachedBranches.Contains(col)) continue;

            // A branch that overlaps another one (a duplicated tree, say) can have its standing spots
            // filed under the other collider. Standing on those spots is standing on this branch too.
            Collider2D twin = ReachedSpotOn(graph, reached, col, settings);
            if (twin != null)
            {
                shared.Add($"{Path(col.transform)} (its spots are filed under {Path(twin.transform)}, which overlaps it)");
                continue;
            }

            string where = $"{Path(col.transform)} at {(Vector2)col.bounds.center}";
            Rigidbody2D body = col.attachedRigidbody;
            if (body != null && body.bodyType == RigidbodyType2D.Dynamic)
            {
                skipped.Add($"{where} (moved by physics, e.g. a branch that breaks)");
            }
            else if (!standableBranches.Contains(col))
            {
                missing.Add($"{where}: no spot with room to stand");
            }
            else
            {
                missing.Add($"{where}: no way there");
            }
        }
        unreachable = missing.Count;

        var moveCounts = new SortedDictionary<string, int>();
        for (int i = 0; i < graph.Nodes.Count; i++)
        {
            if (!reached[i]) continue;
            Count(graph.Nodes[i].edges);
            if (graph.Nodes[i].airEdges != null) Count(graph.Nodes[i].airEdges);
        }

        int candidates = branches.Count - skipped.Count;
        report.AppendLine($"[Mother Squirrel] {sceneName}, from {startName}: " +
                          $"{candidates - missing.Count}/{candidates} branches reachable.");
        report.AppendLine($"  Graph: {graph.SurfaceCount} standing spots, {graph.ClimbCount} grip points, built in " +
                          $"{graph.BuildMilliseconds:F0} ms; {graph.AirEdgesGenerated} air moves worked out in " +
                          $"{floodSeconds:F1} s; {CountTrue(reached)}/{graph.Nodes.Count} nodes reached.");
        report.Append("  Moves available:");
        foreach (KeyValuePair<string, int> pair in moveCounts) report.Append($" {pair.Key}={pair.Value}");
        report.AppendLine();
        foreach (string line in missing) report.AppendLine("  UNREACHABLE " + line);
        foreach (string line in skipped) report.AppendLine("  skipped " + line);
        foreach (string line in shared) report.AppendLine("  reached via an overlapping branch: " + line);
        return report.ToString();

        void Count(List<MotherNavEdge> edges)
        {
            foreach (MotherNavEdge edge in edges)
            {
                string key = edge.kind + (edge.air.glides ? "+Glide" : "") + (edge.air.endsInGrab ? "+Grab" : "");
                moveCounts[key] = moveCounts.TryGetValue(key, out int n) ? n + 1 : 1;
            }
        }
    }

    /// <summary>A reached standing spot whose feet rest on <paramref name="col"/>; returns the collider the spot belongs to.</summary>
    private static Collider2D ReachedSpotOn(MotherNavGraph graph, bool[] reached, Collider2D col, MotherNavSettings settings)
    {
        const float onSurface = 0.15f;
        Bounds bounds = col.bounds;
        bounds.Expand(1f);
        for (int i = 0; i < graph.SurfaceCount; i++)
        {
            if (!reached[i]) continue;
            MotherNavNode node = graph.Nodes[i];
            if (node.collider == col || !bounds.Contains(new Vector3(node.feet.x, node.feet.y, bounds.center.z))) continue;
            if (Vector2.Distance(col.ClosestPoint(node.feet), node.feet) <= onSurface) return node.collider;
        }
        return null;
    }

    /// <summary>The graph node for a pivot position: a standing spot below it, a grip at it, or where a fall from it ends.</summary>
    private static int Locate(MotherNavGraph graph, MotherMoveProfile profile, MotherNavSettings settings, Vector2 pivot)
    {
        int node = graph.FindSurfaceNear(pivot + Vector2.down * profile.feetOffset, 3f, null);
        if (node < 0) node = graph.ClimbNodeNear(pivot, settings.climbSpacing * 1.5f);
        if (node < 0 && graph.TryFallFrom(pivot, out MotherNavEdge fall)) node = fall.to;
        return node;
    }

    private static T FindInScene<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T found = root.GetComponentInChildren<T>();
            if (found != null) return found;
        }
        return null;
    }

    private static bool IsBranch(Collider2D col, MotherNavSettings settings) =>
        col != null && (settings.platformLayers.value & (1 << col.gameObject.layer)) != 0;

    private static int CountTrue(bool[] values)
    {
        int count = 0;
        foreach (bool value in values) if (value) count++;
        return count;
    }

    private static string Path(Transform transform)
    {
        string path = transform.name;
        for (Transform t = transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
        return path;
    }
}
