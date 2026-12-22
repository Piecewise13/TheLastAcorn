using System;
using UnityEngine;

/// <summary>
/// How the mother squirrel moves. The defaults copy the player's tuning on the Player prefab
/// (PlayerMoveManager), so her jumps, leaps and glides follow the same arcs the player's do.
/// Speeds are in world units per second; gravity scales multiply Physics2D.gravity.
/// </summary>
[Serializable]
public class MotherMoveProfile
{
    [Header("Body")]
    [Tooltip("Distance from her pivot (the centre of the sprite) down to her feet, in world units.")]
    public float feetOffset = 1.9f;

    [Tooltip("Box that has to stay clear of solid ground while she is in the air. Roughly the player's " +
             "collider, so she fits anywhere the player fits.")]
    public Vector2 airBodySize = new Vector2(2.6f, 1.6f);

    [Tooltip("Width and height that must be free of solid ground above a spot for her to stand on it.")]
    public Vector2 standClearance = new Vector2(0.6f, 1.8f);

    [Tooltip("Steepest surface, in degrees from flat, she can stand or walk on. Matches the player.")]
    [Range(0f, 89f)] public float maxGroundAngle = 45f;

    [Header("Run")]
    public float runSpeed = 12f;

    [Header("Jump")]
    [Tooltip("Upward speed a jump starts with (the player's jump impulse divided by its mass).")]
    public float jumpVelocity = 8f;
    [Tooltip("Gravity scale while rising, when not gliding.")]
    public float riseGravityScale = 1.8f;
    [Tooltip("Gravity scale while falling, when not gliding.")]
    public float fallGravityScale = 2.8f;

    [Header("Air Control")]
    public float airMoveSpeed = 10f;
    public float airAcceleration = 30f;
    public float airTurnAcceleration = 45f;
    public float airReleaseDeceleration = 10f;
    public float airOverspeedDeceleration = 2f;

    [Header("Climb")]
    [Tooltip("Player climb speed at upgrade level 5 (PlayerUpgradeManager: 8 to 15 over 7 levels).")]
    public float climbSpeed = 11.571429f;
    [Tooltip("How far from her pivot a trunk can be for her to grab it from the ground.")]
    public float climbReach = 1.7f;
    [Tooltip("Angle from straight up of a full sideways climb. At 45 or more she can climb diagonally.")]
    [Range(0f, 80f)] public float sideClimbAngle = 54.5f;
    [Tooltip("Sideways speed of a leap off a trunk, as a multiple of climb speed.")]
    public float leapHorizontalMultiplier = 2f;
    [Tooltip("Upward speed of a leap off a trunk.")]
    public float leapVelocity = 8f;

    [Header("Glide")]
    public bool canGlide = true;
    [Tooltip("Direction the glide pulls toward, in degrees from straight down (90 is level).")]
    public float glideAngle = 105f;
    [Tooltip("Player max glide speed at upgrade level 5 (PlayerUpgradeManager: 35 to 55 over 7 levels).")]
    public float maxGlideSpeed = 49.285713f;
    public float glideGravityScale = 2.8f;
    [Tooltip("How fast her velocity turns onto the glide line at full speed. Player value at upgrade " +
             "level 5 (PlayerUpgradeManager: 1.1 to 1.3 over 7 levels).")]
    public float energyShiftSpeed = 1.2428572f;
    [Tooltip("How fast her velocity turns onto the glide line from a standstill.")]
    public float glideMigrationMinRate = 0.6f;

    public float LeapSpeed => climbSpeed * leapHorizontalMultiplier;
}
