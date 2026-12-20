using System;
using UnityEngine;

/// <summary>
/// What the mother squirrel's navigation graph is built from and how routes are scored.
/// </summary>
[Serializable]
public class MotherNavSettings
{
    [Header("Layers")]
    [Tooltip("Everything she can stand on, branches included. Matches the player's ground layers.")]
    public LayerMask groundLayers;

    [Tooltip("One-way branches. She lands on them from above and passes through them otherwise, " +
             "and glides straight through them, like the player.")]
    public LayerMask platformLayers;

    [Tooltip("Trunks she can climb. Leave Slippery out: she climbs like a grown squirrel and avoids it.")]
    public LayerMask climbableLayers;

    [Header("Sampling")]
    [Tooltip("Spacing of the standing spots sampled along the top of every surface.")]
    [Min(0.25f)] public float surfaceSpacing = 0.75f;

    [Tooltip("Spacing of the grid of grip points inside every climbable trunk.")]
    [Min(0.5f)] public float climbSpacing = 1f;

    [Header("Air")]
    [Tooltip("Longest jump, fall or glide she will plan, in seconds.")]
    [Min(0.5f)] public float maxAirTime = 6f;

    [Tooltip("A glide can be let go of every this many seconds, to drop onto a branch.")]
    [Min(0.02f)] public float glideReleaseInterval = 0.12f;

    [Tooltip("How many let-go points each glide tries.")]
    [Min(0)] public int maxGlideReleases = 20;

    [Header("Route Preferences (seconds added to a move's cost)")]
    public float jumpCost = 0.1f;
    public float leapCost = 0.15f;
    public float glideCost = 0.35f;
    public float mountCost = 0.25f;
    public float grabCost = 0.2f;

    [Tooltip("Falls without gliding further than this cost extra, so she glides down big drops.")]
    public float safeFallHeight = 10f;
    public float fallCostPerUnit = 0.08f;

    [Header("Search")]
    [Tooltip("Speed the route search assumes for its distance estimate. Higher finds cheaper routes, " +
             "lower searches faster.")]
    [Min(1f)] public float heuristicSpeed = 20f;

    [Tooltip("Most graph nodes one route search may open before it gives up.")]
    [Min(100)] public int maxSearchNodes = 200000;

    /// <summary>Fills any mask left empty with the layers the player uses.</summary>
    public void ApplyDefaultLayers()
    {
        if (groundLayers.value == 0) groundLayers = LayerMask.GetMask("Default", "Terrain", "Platform");
        if (platformLayers.value == 0) platformLayers = LayerMask.GetMask("Platform");
        if (climbableLayers.value == 0) climbableLayers = LayerMask.GetMask("Climbable");
    }
}
