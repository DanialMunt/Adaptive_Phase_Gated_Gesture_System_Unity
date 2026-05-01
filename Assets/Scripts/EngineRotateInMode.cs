using UnityEngine;

public class EngineRotateInMode : MonoBehaviour
{
    public ToolModeManager modes;
    public HandTracking handTracking;
    public Transform enginePivot;
    public Camera cam;

    [Header("Mapping")]
    public float degreesPerMeter = 1200f;   // increase if you want 360° with small motion
    public float maxDegPerSec = 900f;

    [Header("Stability")]
    public float deadzoneMetersPerSec = 0.02f; // ignore tiny jitter velocity
    public float velLowPass = 0.18f;           // 0..1 (higher = more responsive)
    public float inertiaDamping = 6.0f;        // higher = stops faster

    [Header("Logging/Debug")]
    public bool onScreenDebug = true;

    Vector3 _prevPos;
    bool _havePrev;

    float _signedSpeedSm;   // m/s along camera right
    float _omega;           // deg/s
    bool _activePrev;

    void Awake()
    {
        if (cam == null) cam = Camera.main;
    }

    void Update()
    {
        if (modes == null || handTracking == null || enginePivot == null || cam == null) return;
        if (handTracking.handSphere == null) return;

        bool active = modes.CurrentMode == ToolModeManager.Mode.Rotate && modes.IsActive;

        Vector3 pos = handTracking.handSphere.transform.position;

        if (active && !_activePrev)
        {
            // entering rotate: reset velocity history
            _havePrev = false;
            _signedSpeedSm = 0f;
        }

        float dt = Mathf.Max(Time.deltaTime, 1e-4f);

        // Compute signed speed along camera-right
        float signedSpeed = 0f;
        if (_havePrev)
        {
            Vector3 v = (pos - _prevPos) / dt;                 // world m/s
            Vector3 right = cam.transform.right;               // screen-right in world
            signedSpeed = Vector3.Dot(v, right);               // + right, - left
        }
        _prevPos = pos;
        _havePrev = true;

        // Low-pass filter speed to kill jitter
        _signedSpeedSm = Mathf.Lerp(_signedSpeedSm, signedSpeed, velLowPass);

        // Deadzone on speed (not position!)
        if (Mathf.Abs(_signedSpeedSm) < deadzoneMetersPerSec)
            _signedSpeedSm = 0f;

        if (!active)
        {
            // inertia decay when not active
            float a = 1f - Mathf.Exp(-inertiaDamping * dt);
            _omega = Mathf.Lerp(_omega, 0f, a);
            _activePrev = false;
            return;
        }

        _activePrev = true;

        // Map speed -> angular velocity
        float omegaTarget = Mathf.Clamp(_signedSpeedSm * degreesPerMeter, -maxDegPerSec, maxDegPerSec);

        // Inertia smoothing on omega
        float a2 = 1f - Mathf.Exp(-inertiaDamping * dt);
        _omega = Mathf.Lerp(_omega, omegaTarget, a2);

        // Apply yaw only (Y axis)
        float yawStep = _omega * dt;
        enginePivot.rotation = Quaternion.AngleAxis(yawStep, Vector3.up) * enginePivot.rotation;

        // Optional: sampled frame log (nice for paper plots)
        CsvEventLogger.I?.MaybeLogFrame(
            mode: modes.CurrentMode.ToString(),
            tool: "rotate",
            state: modes.IsActive ? "Active" : "Inactive",
            previewValue: $"vR={_signedSpeedSm:F3}m/s;omega={_omega:F1}deg/s"
        );
    }

    void OnGUI()
    {
        if (!onScreenDebug) return;
        GUI.Label(new Rect(12, 110, 1600, 22),
            $"[EngineRotate] mode={modes?.CurrentMode} active={modes?.IsActive} vR={_signedSpeedSm:F3}m/s omega={_omega:F1}deg/s");
    }
}
