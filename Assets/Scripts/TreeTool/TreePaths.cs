using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// One path of a built tree. The trunk is the first path and its first point is the base. A branch starts on its
/// parent's line, <see cref="attachT"/> of the way along segment <see cref="attachSegment"/> of the parent's
/// polyline, and its points follow from there. Points are in the tree root's local space.
/// </summary>
[System.Serializable]
public class TreePath
{
    public List<Vector3> points = new List<Vector3>();
    public int parent = -1;
    public int attachSegment;
    public float attachT;
    public int seed;
}

/// <summary>Everything the Tree Builder needs to grow a tree the same way again.</summary>
[System.Serializable]
public class TreeBuildSettings
{
    public TreePieceLibrary library;
    public int speciesIndex;
    public bool scaleToFit = true;
    public float minThickness = 1.2f;
    public bool followPath = true;
    public float maxBendPerPiece = 25f;
    public float varietyTolerance = 8f;
    public float crookedAbove = 12f;
    public float extraForkChance = 0f;
    public bool overrideSortingOrder = false;
    public int baseSortingOrder = 0;

    public TreeBuildSettings Clone() => (TreeBuildSettings)MemberwiseClone();
}

/// <summary>
/// Sits on the root of a tree made with the Tree Builder and keeps the paths it was grown from, so the tree can be
/// reopened and edited at any time (Tools > The Last Acorn > Tree Builder, then click the tree's paths). The
/// generated pieces sit directly under the root, are listed in <see cref="generated"/>, and are replaced whenever
/// the tree is rebuilt; anything else parented to the root is left alone. Move the tree by moving its root.
/// </summary>
[DisallowMultipleComponent]
public class TreePaths : MonoBehaviour
{
    public TreeBuildSettings settings = new TreeBuildSettings();
    public List<TreePath> paths = new List<TreePath>();

    [Tooltip("Pieces the Tree Builder placed under this root. Replaced on every rebuild.")]
    public List<GameObject> generated = new List<GameObject>();

    [Tooltip("The \"Pieces\" container older trees used. Removed on the next rebuild.")]
    [FormerlySerializedAs("pieces"), HideInInspector]
    public Transform legacyPieces;
}
