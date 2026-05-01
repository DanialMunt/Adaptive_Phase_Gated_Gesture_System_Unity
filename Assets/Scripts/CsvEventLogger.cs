using System;
using System.IO;
using System.Text;
using UnityEngine;

public class CsvEventLogger : MonoBehaviour
{
    public static CsvEventLogger I { get; private set; }

    [Header("Session metadata")]
    public string participantId = "P00";
    public string sceneName = "Scene";
    public string taskId = "T00";
    public string runId = ""; // leave empty -> auto

    [Header("Output")]
    public bool autoStart = true;
    public bool flushEveryWrite = false;

    [Header("Optional: frame logging")]
    public bool enableFrameSampling = false;
    public float frameSampleHz = 8f; // 5-10 Hz
    float _nextFrameSample;

    string _path;
    StreamWriter _w;
    bool _started;

    // cached latest model timestamps etc (so every tool can pass minimal data)
    public long lastModelTsMs;
    public string lastPoseLabel = "";
    public float lastPoseConf = 0f;
    public float lastAperture = 0f;
    public float lastPalmAngle = 0f;

    public int phaseGatingEnabledFlag = 1; // 1=ON, 0=OFF
    public void SetPhaseGating(bool on) => phaseGatingEnabledFlag = on ? 1 : 0;

    public static long NowUnityMs()
        => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [Header("Auto flags (heuristics)")]
    public int falseFireWindowMs = 500;          // ACTIVE_ON -> ACTIVE_OFF(lost_gesture) within this = false fire
    public int annotateContextWindowMs = 2000;   // if hover was ON within this, treat as "real annotate context"
   
    [Header("Mode error tuning")]
    public bool considerZoomAsModeErrorDuringAnnotate = false; // Rotate-only by default
    public bool requirePoseMatchForModeError = true;

    public string rotateTriggerPose = "grab";
    public string zoomTriggerPose = "thumbsdown"; // change to "backhand" if that's your actual classifier label

    [Header("Mode blip false-fire")]
    public int modeBlipWindowMs = 500;

    // annotate context tracking (set from AnnotateInMode)
    bool _annotateHoverNow = false;
    long _annotateHoverLastOnUnityMs = 0;

    // active transitions tracking for false_fire
    long _lastActiveOnUnityMs = -1;
    string _lastActiveOnMode = "";

    // recent mode context (optional)
    string _lastMode = "None";
    string _lastEvent = "";
    // mode enter timestamps for mode-blip detection
    long _lastModeEnterUnityMs = -1;
    string _lastModeEnterMode = "";

    // optional: last mode exit too (sometimes useful for debugging)
    long _lastModeExitUnityMs = -1;
    string _lastModeExitMode = "";



    public void MarkAnnotateHover(bool on)
    {
        StartSessionIfNeeded();
        _annotateHoverNow = on;
        if (on) _annotateHoverLastOnUnityMs = NowUnityMs();
    }

    void Awake()
    {
        if (I != null && I != this) { Destroy(gameObject); return; }
        I = this;
        DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        if (autoStart) StartSessionIfNeeded();
    }

    public void StartSessionIfNeeded()
    {
        if (_started) return;

        if (string.IsNullOrWhiteSpace(sceneName))
            sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        if (string.IsNullOrWhiteSpace(runId))
            runId = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        string file = $"log_{participantId}_{sceneName}_{taskId}_{runId}.csv";
        _path = Path.Combine(Application.persistentDataPath, file);

        Directory.CreateDirectory(Application.persistentDataPath);
        _w = new StreamWriter(_path, append: false, Encoding.UTF8);

        _w.WriteLine(string.Join(",",
            "ts_unity_ms",
            "model_ts_ms",
            "scene",
            "participant_id",
            "task_id",
            "tool",
            "mode",
            "event",
            "state",
            "pose_label",
            "pose_conf",
            "aperture",
            "palm_angle",
            "preview_value",
            "confirm_type",
            "abort_reason",
            "latency_ms",
            "phase_gating_enabled",
            "false_fire_flag",
            "mode_error_flag",
            "success_flag",
            "note"
        ));

        _w.Flush();
        _started = true;
        // reset heuristic state to avoid leaks across scene reloads
        _annotateHoverNow = false;
        _annotateHoverLastOnUnityMs = 0;
        _lastActiveOnUnityMs = -1;
        _lastActiveOnMode = "";
        _lastModeEnterUnityMs = -1;
        _lastModeEnterMode = "";
        _lastModeExitUnityMs = -1;
        _lastModeExitMode = "";
        _lastMode = "None";
        _lastEvent = "";

        Debug.Log($"[CsvEventLogger] START -> {_path}");
        LogEvent(tool: "system", mode: "n/a", ev: "SESSION_START", state: "n/a");
    }

    void OnDestroy()
    {
        try
        {
            if (_started)
                LogEvent(tool: "system", mode: "n/a", ev: "SESSION_END", state: "n/a");
        }
        catch { }
        try { _w?.Flush(); _w?.Close(); } catch { }
    }

    static string Esc(string s)
    {
        if (s == null) return "";
        bool need = s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0;
        if (!need) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    public void UpdateModelFrame(long modelTsMs, string poseLabel, float poseConf, float aperture, float palmAngle)
    {
        lastModelTsMs = modelTsMs;
        lastPoseLabel = poseLabel ?? "";
        lastPoseConf = poseConf;
        lastAperture = aperture;
        lastPalmAngle = palmAngle;
    }

    // Main event logger (call this from tools)
    public void LogEvent(
        string tool,
        string mode,
        string ev,
        string state,
        string previewValue = "",
        string confirmType = "",
        string abortReason = "",
        int falseFireFlag = -1,   // -1 => auto
        int modeErrorFlag = -1,   // -1 => auto
        int successFlag = -1,
        string note = ""
    )
    {
        StartSessionIfNeeded();

        long tsUnity = NowUnityMs();
        long modelTs = lastModelTsMs;

        long latency = (modelTs > 0) ? (tsUnity - modelTs) : -1;

        // =========================
        // AUTO FLAGS (RESEARCH-GRADE)
        // =========================

        // 1) Annotate hover context: ON now OR recently ON (tight window)
        bool annotateContext =
            _annotateHoverNow ||
            (_annotateHoverLastOnUnityMs > 0 && (tsUnity - _annotateHoverLastOnUnityMs) <= annotateContextWindowMs);

        // helper: pose matches mode trigger
        bool PoseMatches(string expected)
        {
            if (string.IsNullOrEmpty(expected)) return true;
            return string.Equals(lastPoseLabel ?? "", expected, StringComparison.OrdinalIgnoreCase);
        }

        // Track mode enter/exit times for mode-blip false_fire
        bool isModeEnter = string.Equals(ev, "MODE_ENTER", StringComparison.OrdinalIgnoreCase);
        bool isModeExit = string.Equals(ev, "MODE_EXIT", StringComparison.OrdinalIgnoreCase);
        bool isActiveOn = string.Equals(ev, "ACTIVE_ON", StringComparison.OrdinalIgnoreCase);
        bool isActiveOff = string.Equals(ev, "ACTIVE_OFF", StringComparison.OrdinalIgnoreCase);

        // 2) mode_error_flag (AUTO)
        if (modeErrorFlag < 0)
        {
            modeErrorFlag = 0;

            if (isModeEnter && annotateContext)
            {
                bool isRotate = string.Equals(mode, "Rotate", StringComparison.OrdinalIgnoreCase);
                bool isZoom = string.Equals(mode, "Zoom", StringComparison.OrdinalIgnoreCase);

                // only Rotate by default, Zoom optional
                bool candidate =
                    isRotate ||
                    (considerZoomAsModeErrorDuringAnnotate && isZoom);

                if (candidate)
                {
                    // require that the pose label corresponds to that mode trigger (prevents tagging valid transitions)
                    bool poseOk = true;

                    if (requirePoseMatchForModeError)
                    {
                        if (isRotate) poseOk = PoseMatches(rotateTriggerPose);
                        else if (isZoom) poseOk = PoseMatches(zoomTriggerPose);
                    }

                    if (poseOk)
                        modeErrorFlag = 1;
                }
            }
        }

        // 3) false_fire_flag (AUTO)
        if (falseFireFlag < 0)
        {
            falseFireFlag = 0;

            // A) ACTIVE blip: ACTIVE_ON -> ACTIVE_OFF(lost_gesture) within window
            if (isActiveOn)
            {
                _lastActiveOnUnityMs = tsUnity;
                _lastActiveOnMode = mode ?? "";
            }
            else if (isActiveOff && string.Equals(abortReason, "lost_gesture", StringComparison.OrdinalIgnoreCase))
            {
                if (_lastActiveOnUnityMs > 0 &&
                    !string.IsNullOrEmpty(_lastActiveOnMode) &&
                    string.Equals(_lastActiveOnMode, mode ?? "", StringComparison.OrdinalIgnoreCase) &&
                    (tsUnity - _lastActiveOnUnityMs) <= falseFireWindowMs)
                {
                    falseFireFlag = 1;
                }
            }

            // B) Optional: MODE blip: MODE_ENTER -> MODE_EXIT within window
            // Useful for misclassification causing short wrong-mode activation.
            if (isModeEnter)
            {
                _lastModeEnterUnityMs = tsUnity;
                _lastModeEnterMode = mode ?? "";
            }
            else if (isModeExit)
            {
                _lastModeExitUnityMs = tsUnity;
                _lastModeExitMode = mode ?? "";

                if (_lastModeEnterUnityMs > 0 &&
                    !string.IsNullOrEmpty(_lastModeEnterMode) &&
                    string.Equals(_lastModeEnterMode, mode ?? "", StringComparison.OrdinalIgnoreCase) &&
                    (tsUnity - _lastModeEnterUnityMs) <= modeBlipWindowMs)
                {
                    // IMPORTANT: Do NOT count intentional gesture-based switches as false fires.
                    // "gesture_switch" means user/system switched modes intentionally.
                    if (!string.Equals(abortReason, "gesture_switch", StringComparison.OrdinalIgnoreCase))
                    {
                        falseFireFlag = 1;
                    }
                }
            }

        }
        else
        {
            // still keep trackers updated even if caller forces a manual flag (shouldn't happen after your cleanup)
            if (isActiveOn)
            {
                _lastActiveOnUnityMs = tsUnity;
                _lastActiveOnMode = mode ?? "";
            }
            if (isModeEnter)
            {
                _lastModeEnterUnityMs = tsUnity;
                _lastModeEnterMode = mode ?? "";
            }
            if (isModeExit)
            {
                _lastModeExitUnityMs = tsUnity;
                _lastModeExitMode = mode ?? "";
            }
        }

        _lastMode = mode ?? _lastMode;
        _lastEvent = ev ?? _lastEvent;

        // =========================
        // END AUTO FLAGS
        // =========================


        string line = string.Join(",",
            tsUnity.ToString(),
            modelTs.ToString(),
            Esc(sceneName),
            Esc(participantId),
            Esc(taskId),
            Esc(tool),
            Esc(mode),
            Esc(ev),
            Esc(state),
            Esc(lastPoseLabel),
            lastPoseConf.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
            lastAperture.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
            lastPalmAngle.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
            Esc(previewValue),
            Esc(confirmType),
            Esc(abortReason),
            latency.ToString(),
            phaseGatingEnabledFlag.ToString(),
            falseFireFlag.ToString(),
            modeErrorFlag.ToString(),
            successFlag.ToString(),
            Esc(note)
        );

        _w.WriteLine(line);
        if (flushEveryWrite) _w.Flush();
    }

    // Optional: sampled frame rows for time-series plots (5-10 Hz)
    public void MaybeLogFrame(string mode, string tool, string state, string previewValue = "")
    {
        if (!enableFrameSampling) return;
        if (!_started) StartSessionIfNeeded();

        float period = 1f / Mathf.Max(0.1f, frameSampleHz);
        if (Time.realtimeSinceStartup < _nextFrameSample) return;
        _nextFrameSample = Time.realtimeSinceStartup + period;

        LogEvent(
            tool: tool,
            mode: mode,
            ev: "FRAME",
            state: state,
            previewValue: previewValue
        );
    }

    public string GetPath() => _path;
}
