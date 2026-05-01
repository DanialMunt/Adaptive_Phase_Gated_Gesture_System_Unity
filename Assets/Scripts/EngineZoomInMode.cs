using UnityEngine;

public class EngineZoomInMode : MonoBehaviour
{
    public ToolModeManager modes;
    public HandTracking handTracking;
    public Transform enginePivot;
    public Camera cam;

    [Header("Scale range")]
    public float minScale = 0.90f;
    public float maxScale = 1.18f;

    [Header("Mapping (SCREEN velocity-based)")]
    public float unitsPerPixelPerSec = 0.0016f;  // tune: bigger = more sensitive
    public float maxUnitsPerSec = 1.10f;

    [Header("Stability")]
    public float deadzonePxPerSec = 25f;   // ignore small jitter
    public float velLowPass = 0.20f;       // speed smoothing
    public float tSmoothing = 0.18f;       // output smoothing

    [Header("Logging/Debug")]
    public bool onScreenDebug = true;

    bool _havePrev;
    float _prevScreenY;

    float _vSm;    // px/s
    float _t = 0.5f;
    float _tSm = 0.5f;
    bool _activePrev;

    void Awake()
    {
        if (cam == null) cam = Camera.main;
    }

    void Start()
    {
        if (enginePivot != null)
        {
            float s = enginePivot.localScale.x;
            _t = Mathf.InverseLerp(minScale, maxScale, s);
            _tSm = _t;
        }
    }

    void Update()
    {
        if (modes == null || handTracking == null || enginePivot == null || cam == null) return;
        if (handTracking.handSphere == null) return;

        bool active = modes.CurrentMode == ToolModeManager.Mode.Zoom && modes.IsActive;

        Vector3 w = handTracking.handSphere.transform.position;
        Vector3 sp = cam.WorldToScreenPoint(w);

        float screenY = sp.y;
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);

        if (active && !_activePrev)
        {
            _havePrev = false;
            _vSm = 0f;

            float s = enginePivot.localScale.x;
            _t = Mathf.Clamp01(Mathf.InverseLerp(minScale, maxScale, s));
        }

        float v = 0f;
        if (_havePrev)
            v = (screenY - _prevScreenY) / dt;  // px/s (+up, -down)

        _prevScreenY = screenY;
        _havePrev = true;

        // smooth speed
        _vSm = Mathf.Lerp(_vSm, v, velLowPass);

        // deadzone
        if (Mathf.Abs(_vSm) < deadzonePxPerSec) _vSm = 0f;

        if (!active)
        {
            _activePrev = false;
            return;
        }
        _activePrev = true;

        float tRate = Mathf.Clamp(_vSm * unitsPerPixelPerSec, -maxUnitsPerSec, maxUnitsPerSec);

        _t = Mathf.Clamp01(_t + tRate * dt);
        _tSm = Mathf.Lerp(_tSm, _t, tSmoothing);

        float sOut = Mathf.Lerp(minScale, maxScale, _tSm);
        enginePivot.localScale = new Vector3(sOut, sOut, sOut);

        CsvEventLogger.I?.MaybeLogFrame(
            mode: modes.CurrentMode.ToString(),
            tool: "zoom",
            state: "Active",
            previewValue: $"vYpx={_vSm:F0};t={_tSm:F2};s={sOut:F3}"
        );
    }

    void OnGUI()
    {
        if (!onScreenDebug) return;
        GUI.Label(new Rect(12, 132, 1600, 22),
            $"[EngineZoom] mode={modes?.CurrentMode} active={modes?.IsActive} vYpx={_vSm:F0} t={_tSm:F2}");
    }
}
