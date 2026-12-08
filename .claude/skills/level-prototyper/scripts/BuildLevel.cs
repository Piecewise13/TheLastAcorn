// Level Prototyper: builds a greybox prototype scene from Temp/LevelPrototyper/current.layout.
// Run with: unity command script eval --file .claude/skills/level-prototyper/scripts/BuildLevel.cs
// Roslyn script mode: top-level statements, the last expression is the result.
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

const string LayoutPath = "Temp/LevelPrototyper/current.layout";
const string BasePath = "Assets/Scenes/Prototypes/_PrototypeBase.unity";
const string GreyboxDir = "Assets/Scenes/Prototypes/_Greybox";
const string SpritePath = GreyboxDir + "/White.png";
const string RootName = "LEVEL (generated)";

var prefabKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["mushroom"] = "Assets/Visuals/World/Cave/Mushroom/BouncyMushroom.prefab",
    ["lilypad"] = "Assets/Visuals/World/Forest/Water/Lily Pad.prefab",
    ["spike"] = "Assets/Visuals/World/Cave/Spike/Spike.prefab",
    ["cavevine"] = "Assets/Visuals/World/Cave/Vine/Cave Vine.prefab",
    ["vine"] = "Assets/Visuals/World/Forest/Vine/Vine.prefab",
    ["wind"] = "Assets/Visuals/World/Forest/Wind Gust/Wind Gust.prefab",
    ["water"] = "Assets/Visuals/World/Forest/Water/Water Kill Trigger.prefab",
    ["checkpoint"] = "Assets/Visuals/World/Interactables/Checkpoints/OGCheckpoint/Checkpoint.prefab",
    ["gate"] = "Assets/Visuals/World/Interactables/Checkpoints/Gate.prefab",
    ["acorn"] = "Assets/Visuals/World/Forest/Interactables/Acorns/Acorn.prefab",
    ["goldacorn"] = "Assets/Visuals/World/Forest/Interactables/Acorns/Golden Acorn.prefab",
    ["bat"] = "Assets/Visuals/Obstacles/Bat NPC.prefab",
    ["statue"] = "Assets/Visuals/World/Interactables/End Level Statue/End Level Statue.prefab",
};

var warnings = new List<string>();
var counts = new Dictionary<string, int>();
void Count(string k) { counts[k] = counts.TryGetValue(k, out var c) ? c + 1 : 1; }

// Splits on whitespace, keeps "quoted strings" together, drops # comments.
List<string> Tokenize(string line)
{
    var hash = line.IndexOf('#');
    if (hash >= 0) line = line.Substring(0, hash);
    var tokens = new List<string>();
    var sb = new StringBuilder();
    bool inQuote = false;
    foreach (var ch in line)
    {
        if (ch == '"') { inQuote = !inQuote; continue; }
        if (char.IsWhiteSpace(ch) && !inQuote)
        {
            if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
            continue;
        }
        sb.Append(ch);
    }
    if (sb.Length > 0) tokens.Add(sb.ToString());
    return tokens;
}

float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

string Run()
{
    if (!File.Exists(LayoutPath)) return "ERROR NO_LAYOUT: " + LayoutPath + " not found";
    if (EditorApplication.isPlayingOrWillChangePlaymode) return "ERROR PLAYING: stop Play mode first";

    var lines = File.ReadAllLines(LayoutPath).Select(Tokenize).ToList();

    string scenePath = lines.FirstOrDefault(t => t.Count >= 2 && t[0] == "scene")?[1];
    if (string.IsNullOrEmpty(scenePath) || !scenePath.StartsWith("Assets/Scenes/Prototypes/") || !scenePath.EndsWith(".unity"))
        return "ERROR BAD_SCENE: layout needs 'scene Assets/Scenes/Prototypes/<name>.unity'";
    string theme = lines.FirstOrDefault(t => t.Count >= 2 && t[0] == "theme")?[1] ?? "cave";

    // Never touch unsaved work.
    var dirty = new List<string>();
    for (int i = 0; i < SceneManager.sceneCount; i++)
    {
        var s = SceneManager.GetSceneAt(i);
        if (s.isDirty) dirty.Add(string.IsNullOrEmpty(s.path) ? s.name : s.path);
    }
    if (dirty.Count > 0) return "ERROR DIRTY: unsaved changes in " + string.Join(", ", dirty);

    if (!File.Exists(BasePath)) return "ERROR NO_BASE: run MakeBase.cs first";

    // Scene: copy base on first build, reuse on rebuild.
    if (!File.Exists(scenePath))
    {
        if (!AssetDatabase.CopyAsset(BasePath, scenePath)) return "ERROR COPY_FAILED: " + scenePath;
    }
    var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

    foreach (var go in scene.GetRootGameObjects())
        if (go.name == RootName) UnityEngine.Object.DestroyImmediate(go);
    var root = new GameObject(RootName);
    SceneManager.MoveGameObjectToScene(root, scene);

    // Greybox sprite: a white square, exactly 1 world unit.
    var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
    if (sprite == null)
    {
        Directory.CreateDirectory(GreyboxDir);
        var tex = new Texture2D(4, 4);
        tex.SetPixels(Enumerable.Repeat(Color.white, 16).ToArray());
        File.WriteAllBytes(SpritePath, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(SpritePath);
        var imp = (TextureImporter)AssetImporter.GetAtPath(SpritePath);
        imp.textureType = TextureImporterType.Sprite;
        imp.spritePixelsPerUnit = 4;
        imp.filterMode = FilterMode.Point;
        imp.SaveAndReimport();
        sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
    }

    bool cave = theme.Equals("cave", StringComparison.OrdinalIgnoreCase);
    var colors = new Dictionary<string, Color>
    {
        ["ground"] = cave ? new Color(0.42f, 0.40f, 0.45f) : new Color(0.45f, 0.38f, 0.28f),
        ["climb"] = new Color(0.55f, 0.35f, 0.20f),
        ["slippery"] = new Color(0.30f, 0.70f, 0.35f),
        ["platform"] = new Color(0.30f, 0.50f, 0.85f),
        ["deco"] = cave ? new Color(0.18f, 0.17f, 0.22f) : new Color(0.55f, 0.70f, 0.55f),
    };
    var layers = new Dictionary<string, string>
    {
        ["ground"] = "Terrain", ["climb"] = "Climbable", ["slippery"] = "Slippery", ["platform"] = "Platform",
    };

    Transform Group(string name)
    {
        var t = root.transform.Find(name);
        if (t != null) return t;
        var g = new GameObject(name);
        g.transform.SetParent(root.transform, false);
        return g.transform;
    }

    GameObject Box(string name, string kind, float x, float y, float w, float h, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(x + w / 2f, y + h / 2f, 0f);
        go.transform.localScale = new Vector3(w, h, 1f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = colors[kind];
        sr.sortingOrder = kind == "deco" ? -50 : 0;
        if (kind != "deco")
        {
            go.AddComponent<BoxCollider2D>();
            var layer = LayerMask.NameToLayer(layers[kind]);
            if (layer < 0) warnings.Add("layer missing: " + layers[kind]);
            else go.layer = layer;
        }
        return go;
    }

    void Label(float x, float y, string text, float size)
    {
        var go = new GameObject("Label: " + text);
        go.transform.SetParent(Group("Labels"), false);
        go.transform.position = new Vector3(x, y, 0f);
        var tm = go.AddComponent<TextMesh>();
        tm.text = text;
        tm.fontSize = 64;
        tm.characterSize = size;
        tm.anchor = TextAnchor.LowerLeft;
        tm.color = Color.white;
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font != null) { tm.font = font; go.GetComponent<MeshRenderer>().sharedMaterial = font.material; }
        go.GetComponent<MeshRenderer>().sortingOrder = 100;
    }

    GameObject Prefab(string keyOrPath, float x, float y, float rot, float sx, float sy, Transform parent)
    {
        var path = prefabKeys.TryGetValue(keyOrPath, out var p) ? p : keyOrPath;
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) { warnings.Add("unknown prefab: " + keyOrPath); return null; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
        go.transform.SetParent(parent, true);
        go.transform.position = new Vector3(x, y, 0f);
        go.transform.rotation = Quaternion.Euler(0f, 0f, rot);
        var s = go.transform.localScale;
        go.transform.localScale = new Vector3(s.x * sx, s.y * sy, s.z);
        return go;
    }

    Vector2? spawn = null;
    int lineNo = 0;
    foreach (var t in lines)
    {
        lineNo++;
        if (t.Count == 0) continue;
        try
        {
            switch (t[0])
            {
                case "scene": case "theme": break;
                case "spawn": spawn = new Vector2(F(t[1]), F(t[2])); break;
                case "block":
                {
                    var kind = t[1].ToLowerInvariant();
                    if (!colors.ContainsKey(kind)) { warnings.Add($"line {lineNo}: unknown block kind {kind}"); break; }
                    float x = F(t[2]), y = F(t[3]), w = F(t[4]), h = F(t[5]);
                    var name = t.Count > 6 ? string.Join(" ", t.Skip(6)) : $"{kind} {x},{y}";
                    Box(name, kind, x, y, w, h, Group("Blocks"));
                    if (kind == "climb")
                    {
                        // Thin standable cap so the top of a climb wall is ground.
                        var cap = new GameObject(name + " cap");
                        cap.transform.SetParent(Group("Blocks"), false);
                        cap.transform.position = new Vector3(x + w / 2f, y + h - 0.05f, 0f);
                        cap.AddComponent<BoxCollider2D>().size = new Vector2(w, 0.1f);
                        cap.layer = LayerMask.NameToLayer("Terrain");
                    }
                    Count(kind);
                    break;
                }
                case "prefab":
                {
                    float rot = t.Count > 4 ? F(t[4]) : 0f;
                    float sx = t.Count > 5 ? F(t[5]) : 1f;
                    float sy = t.Count > 6 ? F(t[6]) : 1f;
                    if (Prefab(t[1], F(t[2]), F(t[3]), rot, sx, sy, Group("Prefabs")) != null) Count(t[1]);
                    break;
                }
                case "room":
                {
                    // room <x> <y> <name...>: checkpoint at the entrance plus a title.
                    float x = F(t[1]), y = F(t[2]);
                    var name = string.Join(" ", t.Skip(3));
                    Prefab("checkpoint", x + 1f, y, 0f, 1f, 1f, Group("Prefabs"));
                    Label(x, y + 7f, name, 0.12f);
                    Count("room");
                    break;
                }
                case "label":
                    Label(F(t[1]), F(t[2]), string.Join(" ", t.Skip(3)), 0.06f);
                    Count("label");
                    break;
                default:
                    warnings.Add($"line {lineNo}: unknown command {t[0]}");
                    break;
            }
        }
        catch (Exception e)
        {
            warnings.Add($"line {lineNo}: {string.Join(" ", t)} -> {e.GetType().Name}");
        }
    }

    if (spawn.HasValue)
    {
        var player = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Player");
        if (player == null) warnings.Add("no root 'Player' object to move to spawn");
        else player.transform.position = new Vector3(spawn.Value.x, spawn.Value.y, player.transform.position.z);
    }

    EditorSceneManager.MarkSceneDirty(scene);
    EditorSceneManager.SaveScene(scene);
    Selection.activeGameObject = root;

    var summary = "OK " + scenePath + " | " + string.Join(", ", counts.Select(kv => kv.Key + "=" + kv.Value));
    if (warnings.Count > 0) summary += " | WARNINGS: " + string.Join("; ", warnings);
    return summary;
}

Run()
