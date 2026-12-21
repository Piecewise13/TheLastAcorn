using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Rains physics acorns over the credits when <see cref="StartRain"/> is called (the credits gate
/// does this once it lights up). The acorns are created inactive in Awake, while the screen is
/// still white from the Level 3 transition, so the rain itself only has to switch them on.
/// </summary>
public class AcornRain : MonoBehaviour
{
    [Tooltip("Acorn with a SpriteRenderer, Rigidbody2D and a solid Collider2D.")]
    [SerializeField] private GameObject acornPrefab;

    [SerializeField, Min(1)] private int count = 50;

    [Tooltip("Seconds over which the acorns are released, so they fall as rain, not a block.")]
    [SerializeField, Min(0f)] private float releaseOver = 2.5f;

    [Tooltip("Spawn this far above the top of the camera view.")]
    [SerializeField] private float spawnAboveView = 6f;

    [Tooltip("Fraction of the view width acorns spawn across (centred).")]
    [SerializeField, Range(0.1f, 1.2f)] private float spawnWidth = 0.95f;

    [SerializeField] private Vector2 scaleRange = new Vector2(1.3f, 1.8f);
    [SerializeField] private float maxSpin = 240f;

    private readonly List<GameObject> pool = new List<GameObject>();
    private bool started;

    private void Awake()
    {
        if (acornPrefab == null) return;

        for (int i = 0; i < count; i++)
        {
            GameObject acorn = Instantiate(acornPrefab, transform);
            acorn.name = $"Rain Acorn {i + 1}";
            acorn.SetActive(false);
            pool.Add(acorn);
        }
    }

    /// <summary>Releases the pooled acorns over <see cref="releaseOver"/> seconds. Runs once.</summary>
    public void StartRain()
    {
        if (started) return;
        started = true;
        Release(destroyCancellationToken).Forget();
    }

    private async UniTask Release(CancellationToken cancellationToken)
    {
        float gap = pool.Count > 1 ? releaseOver / (pool.Count - 1) : 0f;
        for (int i = 0; i < pool.Count; i++)
        {
            Drop(pool[i]);
            if (gap > 0f)
            {
                await UniTask.WaitForSeconds(gap, cancellationToken: cancellationToken);
            }
        }
    }

    private void Drop(GameObject acorn)
    {
        Camera cam = Camera.main;
        Vector3 centre = cam != null ? cam.transform.position : transform.position;
        float halfHeight = cam != null ? cam.orthographicSize : 30f;
        float halfWidth = cam != null ? halfHeight * cam.aspect : 50f;

        float x = centre.x + Random.Range(-halfWidth, halfWidth) * spawnWidth;
        float y = centre.y + halfHeight + spawnAboveView + Random.Range(0f, 8f);

        acorn.transform.SetPositionAndRotation(new Vector3(x, y, 0f), Quaternion.Euler(0f, 0f, Random.Range(-30f, 30f)));
        acorn.transform.localScale = Vector3.one * Random.Range(scaleRange.x, scaleRange.y);
        acorn.SetActive(true);

        if (acorn.TryGetComponent(out Rigidbody2D body))
        {
            body.linearVelocity = new Vector2(Random.Range(-2f, 2f), Random.Range(-4f, 0f));
            body.angularVelocity = Random.Range(-maxSpin, maxSpin);
        }
    }
}
