using UnityEngine;
using Player;

/// <summary>
/// The squirrel's movement sound, played by Satie: a loop per state that follows its speed,
/// and one-shots driven by the physics (a step per stride on grass, landings, bumps, grabs).
/// </summary>
public class SatieSquirrelMovement : MonoBehaviour
{
    [Header("Links")]
    [SerializeField] private PlayerMoveManager  player;
    [SerializeField] private Rigidbody2D rb;

    [System.Serializable]
    public struct StateAudio
    {
        public AudioClip clip;
        public Vector2 speedRange;
        public Vector2 volumeRange;
        public Vector2 pitchRange;
    }

    [Header("Grounded")]
    [SerializeField] private StateAudio grounded = new()
    {
        speedRange  = new(0.2f, 6f),
        volumeRange = new(0f, 0.8f),
        pitchRange  = new(0.95f, 1.15f)
    };

    [Header("Climb (constant)")]
    [SerializeField] private StateAudio climb = new()
    {
        volumeRange = new(0.7f, 0.7f),
        pitchRange  = new(1f,    1f)
    };

    [Header("Glide")]
    [SerializeField] private StateAudio glide = new()
    {
        speedRange  = new(2f, 12f),
        volumeRange = new(0f, 1f),
        pitchRange  = new(0.95f, 1.15f)
    };

    [Header("Fall")]
    [SerializeField] private StateAudio fall = new()
    {
        speedRange  = new(2f, 15f),
        volumeRange = new(0f, 1f),
        pitchRange  = new(0.95f, 1.15f)
    };

    [Header("Stunned (constant)")]
    [SerializeField] private StateAudio stunned = new()
    {
        volumeRange = new(1f, 1f),
        pitchRange  = new(1f, 1f)
    };

    [Header("Jump (one-shot)")]
    [SerializeField] private SatiePlayer jumpPlayer;

    [SerializeField] private bool enablePitchBend = true;

    [Header("Physical sounds")]
    [Tooltip("Ground covered between two steps on grass, in world units.")]
    [SerializeField] private float strideLength = 1.5f;
    [Tooltip("Below this speed there are no steps: the squirrel is sliding to a stop.")]
    [SerializeField] private float minStepSpeed = 1.5f;
    [Tooltip("Fall speeds that give the quietest and the loudest landing.")]
    [SerializeField] private Vector2 landSpeedRange = new(3f, 25f);
    [Tooltip("Sideways speeds that give the softest bump and the hardest.")]
    [SerializeField] private Vector2 bumpSpeedRange = new(4f, 16f);

    // The loop that is up in Satie right now, if any.
    private AudioClip current;
    private PlayerState lastState = (PlayerState)(-1);

    private float strideLeft;      // ground left before the next step sounds
    private float airSpeed;        // how fast the squirrel was coming down while in the air
    private float lastSideSpeed;   // sideways speed one physics step ago
    private float nextBumpTime;
    private int woodLayers, groundLayers;
    private bool cave;
    private readonly ContactPoint2D[] contacts = new ContactPoint2D[8];

    void Awake()
    {

        if (!player) player = GetComponentInParent<PlayerMoveManager>();
        if (!rb)     rb     = player.GetComponent<Rigidbody2D>();

        woodLayers = LayerMask.GetMask("Platform", "Climbable");
        groundLayers = LayerMask.GetMask("Default", "Terrain", "Platform", "Climbable", "Slippery");
        cave = gameObject.scene.name.Contains("Cave");
    }

    // The physics tells the bumps: most of the sideways speed gone in one step, against something to the side.
    void FixedUpdate()
    {
        Vector2 velocity = rb.linearVelocity;
        PlayerState state = player.GetPlayerState();

        if (state == PlayerState.Fall || state == PlayerState.Glide) airSpeed = Mathf.Max(0f, -velocity.y);

        float sideSpeed = Mathf.Abs(velocity.x);
        bool stopped = lastSideSpeed >= bumpSpeedRange.x && sideSpeed < lastSideSpeed * 0.3f;
        if (stopped && Time.time >= nextBumpTime && state != PlayerState.Locked && TouchingSide())
        {
            nextBumpTime = Time.time + 0.25f;
            float force = Mathf.InverseLerp(bumpSpeedRange.x, bumpSpeedRange.y, lastSideSpeed);
            SatieAudio.PlayOnce(force > 0.6f ? "bump_wood_hard" : "bump_wood_soft", Mathf.Lerp(0.5f, 1f, force));
        }
        lastSideSpeed = sideSpeed;
    }

    bool TouchingSide()
    {
        int count = rb.GetContacts(contacts);
        for (int i = 0; i < count; i++)
            if (Mathf.Abs(contacts[i].normal.x) > 0.7f) return true;
        return false;
    }

    // "grass", "wood" or "stone": what is under the squirrel.
    string Surface()
    {
        if (cave) return "stone";
        RaycastHit2D hit = Physics2D.Raycast(rb.position, Vector2.down, 3f, groundLayers);
        if (hit.collider != null && (woodLayers & (1 << hit.collider.gameObject.layer)) != 0) return "wood";
        return "grass";
    }

    void OnStateEntered(PlayerState state, PlayerState previous)
    {
        bool wasInAir = previous == PlayerState.Fall || previous == PlayerState.Glide;

        if (state == PlayerState.Grounded && wasInAir && airSpeed >= landSpeedRange.x)
        {
            float force = Mathf.InverseLerp(landSpeedRange.x, landSpeedRange.y, airSpeed);
            SatieAudio.PlayOnce(Surface() == "grass" ? "land_grass" : "bump_wood_soft", Mathf.Lerp(0.4f, 1f, force));
        }

        if (state == PlayerState.Climb) SatieAudio.PlayOnce("climb_grab", 0.8f);
        if (state == PlayerState.Grounded) strideLeft = 0f; // the first step sounds at once
        airSpeed = 0f;
    }

    void OnEnable()  => PlayerMoveManager.Jumped += OnJump;
    void OnDisable()
    {
        PlayerMoveManager.Jumped -= OnJump;
        SatieAudio.SetLoop(current, 0f);
        current = null;
        lastState = (PlayerState)(-1);
    }

    void Update()
    {
        var state = player.GetPlayerState();

        if (state != lastState)
        {
            OnStateEntered(state, lastState);
            lastState = state;
            AudioClip next = GetSettings(state).clip;
            if (next != current) SatieAudio.SetLoop(current, 0f);
            current = next;
        }

        if (!current) return;

        var set = GetSettings(state);

        if (state == PlayerState.Climb || state == PlayerState.STUNNED)
        {
            SatieAudio.SetLoop(current, set.volumeRange.y, set.pitchRange.y);
            return;
        }

        float vel = state == PlayerState.Fall ? Mathf.Abs(rb.linearVelocity.y)
                                              : Mathf.Abs(rb.linearVelocity.x);

        float vol = Remap(vel, set.speedRange, set.volumeRange);

        // On grass every stride is its own step, so it starts and stops with the feet. Other ground keeps the loop.
        if (state == PlayerState.Grounded && Surface() == "grass")
        {
            SatieAudio.SetLoop(current, 0f);
            if (vel < minStepSpeed) { strideLeft = 0f; return; }

            strideLeft -= vel * Time.deltaTime;
            if (strideLeft > 0f) return;
            // No two steps alike: either of two pitches, a level and a stride that vary a little each time.
            strideLeft = strideLength * Random.Range(0.8f, 1.2f);
            float level = Mathf.Lerp(0.45f, 1f, Mathf.InverseLerp(set.speedRange.x, set.speedRange.y, vel));
            SatieAudio.PlayOnce(Random.value < 0.5f ? "step_grass_a" : "step_grass_b", level * Random.Range(0.7f, 1f));
            return;
        }
        SatieAudio.SetLoop(current, vol, enablePitchBend ? Remap(vol, set.volumeRange, set.pitchRange) : 1f);
    }

    void OnJump()
    {
        if (jumpPlayer) jumpPlayer.Play();
    }

    StateAudio GetSettings(PlayerState s) => s switch
    {
        PlayerState.Grounded => grounded,
        PlayerState.Climb    => climb,
        PlayerState.Glide    => glide,
        PlayerState.Fall     => fall,
        PlayerState.STUNNED  => stunned,
        _                    => default
    };

    static float Remap(float v, Vector2 inR, Vector2 outR)
    {
        float t = Mathf.InverseLerp(inR.x, inR.y, v);
        return Mathf.Lerp(outR.x, outR.y, t);
    }
}
