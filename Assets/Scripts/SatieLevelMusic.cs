using UnityEngine;
using System.Collections;

/// <summary>
/// The level's music, played by Satie: ambience, a bass drone that grows with what happens
/// (movement, height, acorns found), and a melody phrase for each acorn.
/// </summary>
public class SatieLevelMusic : MonoBehaviour
{
    //  Audio players
    [Header("Layers")]
    public SatiePlayer ambiencePlayer;
    public SatiePlayer dronePlayer;
    [Tooltip("acornLayers[0] plays at 1st acorn, acornLayers[1] at 2nd, etc. Up to 5.")]
    public SatiePlayer[] acornLayers = new SatiePlayer[5];

    [Header("Fades")]
    [Range(0, 5)] [SerializeField] private float fadeTime = 2.5f;
    [Tooltip("If true, the previously-played acorn layer fades out when a new one starts.")]
    public bool fadePrevious = true;

    [Header("Acorn melodies (Satie synth)")]
    [Range(0f, 1f)] [SerializeField] private float melodyVolume = 1f;

    [Header("Adaptive drone (Satie synth)")]
    [Tooltip("Speed at which the warm layer is fully in.")]
    [SerializeField] private float fullMotionSpeed = 8f;
    [Tooltip("Seconds for a layer to come in, and to leave.")]
    [SerializeField] private Vector2 layerFade = new(2.5f, 7f);

    [Tooltip("Level of the cave's bass drone, as the drone player's volume is for the forest's.")]
    [Range(0f, 1f)] [SerializeField] private float caveDroneVolume = 0.1f;

    // A cave scene has its own drone: A dorian, darker. Same layers, other names in the Satie scene.
    private bool cave;
    private string layers = "drone";
    private Rigidbody2D playerBody;
    private float warm, air, bloom;   // layer levels, 0 to 1
    private float master = 1f;        // goes to 0 when the level's audio fades out
    private bool fadingOut;

    //  Progress tracking
    int targetScore;
    int lastScore = -1;
    int melodyCount = -1; // how many acorn_melody_N the Satie scene has, counted on first use

    void Awake()
    {
        targetScore = FindFirstObjectByType<ScoreManager>()?.GetMinimumScore() ?? 0;

        if (ambiencePlayer != null) ambiencePlayer.Play();
        cave = gameObject.scene.name.Contains("Cave");
        layers = cave ? "cave" : "drone";
        // The drone player plays the forest's drone on its own (playOnEnable): off in a cave.
        if (dronePlayer != null && cave) dronePlayer.enabled = false;
        if (dronePlayer != null && !cave) dronePlayer.Play();
    }

    void OnEnable()
    {
        StartCoroutine(SubscribeWhenReady());
    }

    void OnDisable()
    {
        if (LevelScoreManager.Instance != null)
            LevelScoreManager.Instance.OnLevelScoreChanged -= HandleScoreChanged;
        if (cave) SatieAudio.SetLoop("cave_drone", 0f);
        SatieAudio.SetLoop(layers + "_warm", 0f);
        SatieAudio.SetLoop(layers + "_air", 0f);
        SatieAudio.SetLoop(layers + "_bloom", 0f);
    }

    IEnumerator SubscribeWhenReady()
    {
        while (LevelScoreManager.Instance == null) yield return null;
        LevelScoreManager.Instance.OnLevelScoreChanged += HandleScoreChanged;
        HandleScoreChanged(LevelScoreManager.Instance.CurrentLevelScore);
    }

    // Bass alone at rest. Moving brings the warm layer, air time and climbing the high one, acorns the glints.
    void Update()
    {
        var states = Player.PlayerStateManager.Instance;
        if (states == null || states.playerGameObject == null) return;
        if (playerBody == null) playerBody = states.playerGameObject.GetComponent<Rigidbody2D>();

        var state = states.CurrentState;
        bool moving = state != Player.PlayerState.Locked && state != Player.PlayerState.STUNNED;
        float motion = moving && playerBody != null ? Mathf.Clamp01(playerBody.linearVelocity.magnitude / fullMotionSpeed) : 0f;
        bool high = state == Player.PlayerState.Glide || state == Player.PlayerState.RidingOwl || state == Player.PlayerState.VineSwinging;
        float airTarget = high ? 1f : state == Player.PlayerState.Climb || state == Player.PlayerState.Fall ? 0.5f : 0f;

        if (melodyCount < 0) CountMelodies();
        float found = melodyCount > 0 ? Mathf.Clamp01((float)Mathf.Max(lastScore, 0) / melodyCount) : 0f;

        warm  = Approach(warm, motion);
        air   = Approach(air, airTarget);
        bloom = Approach(bloom, found);
        master = Mathf.MoveTowards(master, fadingOut ? 0f : 1f, Time.deltaTime / Mathf.Max(fadeTime, 0.01f));

        if (cave) SatieAudio.SetLoop("cave_drone", caveDroneVolume * master);
        SatieAudio.SetLoop(layers + "_warm", warm * master);
        SatieAudio.SetLoop(layers + "_air", air * master);
        SatieAudio.SetLoop(layers + "_bloom", bloom * master);
    }

    float Approach(float level, float target)
    {
        float seconds = target > level ? layerFade.x : layerFade.y;
        return Mathf.MoveTowards(level, target, Time.deltaTime / Mathf.Max(seconds, 0.01f));
    }

    void CountMelodies()
    {
        melodyCount = 0;
        while (SatieAudio.Has("acorn_melody_" + (melodyCount + 1))) melodyCount++;
    }

    void HandleScoreChanged(int newScore)
    {
        // The first call only reports the score the level starts with: no melody for that.
        bool collected = lastScore >= 0 && newScore > lastScore;
        lastScore = newScore;
        if (!collected) return;

        if (melodyCount < 0) CountMelodies();
        if (melodyCount == 0) return;

        // One phrase per acorn, in order: together they are one tune. Past the last, it starts over.
        int melody = (newScore - 1) % melodyCount + 1;
        SatieAudio.PlayOnce("acorn_melody_" + melody, melodyVolume);
    }

    public void FadeOutAudio()
    {
        fadingOut = true;
        if (ambiencePlayer != null) ambiencePlayer.FadeOut(fadeTime);
        if (dronePlayer    != null) dronePlayer.FadeOut(fadeTime);
        foreach (var p in acornLayers)
            if (p != null) p.FadeOut(fadeTime);
    }
}
