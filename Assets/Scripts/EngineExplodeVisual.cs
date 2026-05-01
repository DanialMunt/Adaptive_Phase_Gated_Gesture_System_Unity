using System.Collections.Generic;
using UnityEngine;

public class EngineExplodeVisual : MonoBehaviour
{
    [Header("Explode")]
    public float explodeDistance = 0.18f;  // tune
    public float smooth = 0.12f;

    [Header("Runtime")]
    [Range(0f, 1f)] public float factor = 0f; // 0 closed, 1 exploded

    struct Part
    {
        public Transform t;
        public Vector3 baseLocal;
        public Vector3 dirLocal;
    }

    readonly List<Part> _parts = new();
    float _factorSm;

    void Awake()
    {
        CacheParts();
        _factorSm = factor;
    }

    void CacheParts()
    {
        _parts.Clear();

        // compute bounds center in world
        var rends = GetComponentsInChildren<Renderer>(true);
        if (rends.Length == 0) return;

        Bounds b = rends[0].bounds;
        for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
        Vector3 centerW = b.center;

        foreach (var r in rends)
        {
            var t = r.transform;

            // use renderer center to compute outward direction
            Vector3 dirW = (r.bounds.center - centerW);
            if (dirW.sqrMagnitude < 1e-6f) dirW = (t.position - centerW);
            if (dirW.sqrMagnitude < 1e-6f) dirW = Vector3.right;

            dirW.Normalize();

            // store direction in local space of EnginePartsRoot
            Vector3 dirLocal = transform.InverseTransformDirection(dirW);

            _parts.Add(new Part
            {
                t = t,
                baseLocal = t.localPosition,
                dirLocal = dirLocal
            });
        }
    }

    void LateUpdate()
    {
        _factorSm = Mathf.Lerp(_factorSm, factor, smooth);

        foreach (var p in _parts)
        {
            Vector3 target = p.baseLocal + p.dirLocal * explodeDistance * _factorSm;
            p.t.localPosition = Vector3.Lerp(p.t.localPosition, target, smooth);
        }
    }

    public void SetExploded(bool exploded)
    {
        factor = exploded ? 1f : 0f;

        CsvEventLogger.I?.LogEvent(
    tool: "explode",
    mode: "Explode",
    ev: exploded ? "VISUAL_ON" : "VISUAL_OFF",
    state: exploded ? "Exploded" : "Closed",
    previewValue: $"dist={explodeDistance:F3}"
);

    }
}
