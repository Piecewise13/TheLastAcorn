using UnityEngine;

/// <summary>
/// Keeps a PlatformEffector2D's one-way direction pointing at world up, however the branch is rotated.
/// Runs in edit mode so the effector gizmo follows the branch while you place it.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(PlatformEffector2D))]
public class EffectorFaceWorldUp : MonoBehaviour
{
    private PlatformEffector2D effector;

    private void OnEnable()
    {
        effector = GetComponent<PlatformEffector2D>();
        Apply();
    }

    private void Update()
    {
        // Branches are static at runtime; only edit-mode rotation needs tracking.
        if (!Application.isPlaying)
            Apply();
    }

    private void Apply()
    {
        // World up expressed in the branch's local space; the offset is its angle from local up.
        Vector2 localUp = transform.InverseTransformDirection(Vector3.up);
        float offset = Vector2.SignedAngle(Vector2.up, localUp);

        if (!Mathf.Approximately(effector.rotationalOffset, offset))
            effector.rotationalOffset = offset;
    }
}
