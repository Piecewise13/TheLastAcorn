using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Satie.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The game's one door to sound. Every clip is played by Satie under the clip's file name;
/// nothing plays through a Unity AudioSource of the game's own.
/// </summary>
public static class SatieAudio
{
    private static readonly Dictionary<AudioClip, string> names = new();
    private static readonly HashSet<string> warned = new();

    // The room the open scene rings in: "cave_" in a cave scene, nothing outdoors. The Satie scene has
    // a twin of every sound for the cave (cave_<name>) that carries the cave's reverb.
    private static string room = "";
    private static Scene roomScene;
    private static readonly HashSet<string> loopsUp = new();

    private static string Room()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene == roomScene) return room;
        roomScene = scene;
        string next = scene.name.Contains("Cave") ? "cave_" : "";
        if (next != room)
        {
            // Loops left up in the room we are leaving would play on under the new one.
            foreach (string loop in loopsUp) SatieCore.Signal(loop + "_level", 0f);
            loopsUp.Clear();
            room = next;
        }
        return room;
    }

    // Before the first scene, so the scene's own Awake calls already reach Satie.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Boot()
    {
        names.Clear();
        warned.Clear();
        loopsUp.Clear();
        room = "";
        roomScene = default;
        if (SatieCoreBehaviour.Instance != null || Resources.Load<TextAsset>("SatieCore/scene.manifest") == null) return;

        var go = new GameObject("Satie");
        go.SetActive(false);
        var core = go.AddComponent<SatieCoreBehaviour>();
        core.output = SatieOutput.StereoMix; // one finished mix, as the game's sounds were all 2D
        core.masterGain = MasterGain();
        // Ears that never move. With the camera as the ears, a one-shot stayed where it was fired and
        // faded as the camera followed the squirrel away from it.
        core.listener = go.transform;
        Object.DontDestroyOnLoad(go);
        go.SetActive(true);
    }

    /// <summary>Plays a clip once at a volume of 0 to 1.</summary>
    public static void PlayOnce(AudioClip clip, float volume)
    {
        if (clip != null) PlayOnce(Name(clip), volume);
    }

    /// <summary>Plays a sound of the Satie scene by its name, for sounds that have no clip in the project.</summary>
    public static void PlayOnce(string name, float volume)
    {
        if (string.IsNullOrEmpty(name) || volume <= 0f) return;
        SatieCoreBehaviour core = SatieCoreBehaviour.Instance;
        if (core == null || core.Session == null) { Missing(name); return; }
        string inRoom = Room() + name;
        if (core.Session.HasEvent(inRoom)) name = inRoom;
        else if (!core.Session.HasEvent(name)) { Missing(name); return; }
        core.Session.EventLevelled(name, null, null, null, Mathf.Clamp01(volume));
    }

    /// <summary>True when the Satie scene has a sound of this name.</summary>
    public static bool Has(string name)
    {
        SatieCoreBehaviour core = SatieCoreBehaviour.Instance;
        return core != null && core.Session != null && core.Session.HasEvent(name);
    }

    /// <summary>Sets a looping clip's volume (0 is silent) and pitch. The loop is always running in Satie.</summary>
    public static void SetLoop(AudioClip clip, float volume, float pitch = 1f)
    {
        if (clip == null) return;
        // No session while the game is closing: nothing to turn down, and nothing to warn about.
        if (SatieCoreBehaviour.Instance == null || SatieCoreBehaviour.Instance.Session == null) return;
        SetLoop(Name(clip), volume, pitch);
    }

    /// <summary>Sets the volume and pitch of a loop by its name in the Satie scene.</summary>
    public static void SetLoop(string name, float volume, float pitch = 1f)
    {
        if (SatieCoreBehaviour.Instance == null || SatieCoreBehaviour.Instance.Session == null) return;
        string inRoom = Room() + name;
        if (SatieCore.Signal(inRoom + "_level", Mathf.Clamp01(volume))) name = inRoom;
        else if (!SatieCore.Signal(name + "_level", Mathf.Clamp01(volume))) { Missing(name + " (loop)"); return; }
        if (volume > 0f) loopsUp.Add(name); else loopsUp.Remove(name);
        SatieCore.Signal(name + "_pitch", Mathf.Clamp(Mathf.Abs(pitch), 0.25f, 4f));
    }

    // Same rule as Satie/tools/make_scene.py: file name, lower case, anything else becomes _.
    private static string Name(AudioClip clip)
    {
        if (names.TryGetValue(clip, out string known)) return known;

        var sb = new StringBuilder();
        foreach (char raw in clip.name)
        {
            char c = char.ToLowerInvariant(raw);
            bool keep = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
            if (keep) sb.Append(c);
            else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
        }

        string name = sb.ToString().Trim('_');
        names[clip] = name;
        return name;
    }

    // Satie evens every file's loudness; this factor puts the mix back at the files' own level.
    private static float MasterGain()
    {
        var text = Resources.Load<TextAsset>("SatieCore/master_gain");
        return text != null && float.TryParse(text.text, NumberStyles.Float, CultureInfo.InvariantCulture, out float gain) ? gain : 1f;
    }

    private static void Missing(string name)
    {
        if (warned.Add(name))
            Debug.LogWarning($"SatieAudio: '{name}' is not in the Satie scene. Add its file to Satie/tools/make_scene.py and run it.");
    }
}
