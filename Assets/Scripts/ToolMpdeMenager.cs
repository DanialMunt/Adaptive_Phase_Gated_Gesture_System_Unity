using System;
using UnityEngine;

public class ToolModeManager : MonoBehaviour
{
    public enum Mode { None, Rotate, Zoom, Annotate }

    [Header("Input")]
    public HandTracking handTracking;
    public bool useRightHand = true;

    [Header("Mode gestures (lowercase)")]
    public string rotateGesture = "grab";
    public string zoomGesture = "thumbsdown";
    public string annotateGesture = "onepointforward";

    [Header("Confirm gesture (one-frame signal)")]
    public string confirmGesture = "thumbsup";

    [Header("Mode switching")]
    public float modeHoldSeconds = 0.18f;     // hold to select/switch mode
    public float switchGraceSeconds = 0.35f;  // tolerate empty/mislabels while deciding
    public KeyCode resetKey = KeyCode.R;      // set Mode=None

    [Header("Active gating (STRICT)")]
    public float activeGraceSeconds = 0.20f;  // tolerate brief gesture drops while using tool

    [Header("Global Phase Gating Toggle")]
    public bool phaseGatingEnabled = true;
    public KeyCode togglePhaseGatingKey = KeyCode.G; // press to toggle ON/OFF (logged)

    [Header("Gating (global)")]
    public bool requireSliceCommitted = true;
    public SliceGestureDriver sliceDriver;
    public KeyCode forceAllowKey = KeyCode.F;

    [Header("Annotate ownership lock (prevents mislabel switching)")]
    public bool annotateOwnershipLock = true;

    [Tooltip("While in Annotate, tolerate mislabels for this long without dropping IsActive")]
    public float annotateStickyActiveSeconds = 0.45f;

    [Tooltip("To leave Annotate to Rotate/Zoom, the other mode gesture must be stable for this hold time (when gating is ON).")]
    public float leaveAnnotateHoldSeconds = 0.40f;

    [Tooltip("Optional: require confirm gesture to leave Annotate (when gating is ON).")]
    public bool requireConfirmToLeaveAnnotate = false;

    [Header("Debug")]
    public bool onScreenDebug = true;

    // logging trackers
    Mode _prevMode = Mode.None;
    bool _prevActive = false;
    bool _prevGateOk = true;

    public Mode CurrentMode { get; private set; } = Mode.None;
    public bool IsActive { get; private set; } = false;
    public bool ConfirmPressedThisFrame { get; private set; } = false;
    public string ActiveGesture { get; private set; } = "";

    string _g = "";
    float _hold = 0f;
    float _lost = 0f;
    float _activeLost = 0f;

    bool _confirmWasDown = false;

    // --- ownership timers ---
    float _annotateLastGoodTime = -999f;     // Time.time when we last saw annotateGesture while in Annotate mode
    float _leaveAnnotateHold = 0f;           // stable hold time for leaving Annotate

    void Update()
    {
        // 0) Toggle phase gating
        if (Input.GetKeyDown(togglePhaseGatingKey))
        {
            phaseGatingEnabled = !phaseGatingEnabled;

            // write gating state into logger so every row has it
            if (CsvEventLogger.I != null)
            {
                CsvEventLogger.I.SetPhaseGating(phaseGatingEnabled);
                CsvEventLogger.I.LogEvent(
                    tool: "system",
                    mode: CurrentMode.ToString(),
                    ev: phaseGatingEnabled ? "PHASE_GATING_ON" : "PHASE_GATING_OFF",
                    state: "n/a",
                    confirmType: "key",
                    note: "toggle"
                );
            }
        }

        // always keep logger in sync
        CsvEventLogger.I?.SetPhaseGating(phaseGatingEnabled);

        ConfirmPressedThisFrame = false;

        if (handTracking == null) return;

        _g = GetGesture();
        ActiveGesture = _g;

        // confirm pulse (one-frame on rising edge)
        bool confirmDown = string.Equals(_g, confirmGesture, StringComparison.OrdinalIgnoreCase);
        ConfirmPressedThisFrame = confirmDown && !_confirmWasDown;
        _confirmWasDown = confirmDown;

        // 1) Reset key
        if (Input.GetKeyDown(resetKey))
        {
            if (CsvEventLogger.I != null)
            {
                if (CurrentMode != Mode.None)
                {
                    CsvEventLogger.I.LogEvent(
                        tool: "system",
                        mode: CurrentMode.ToString(),
                        ev: "MODE_EXIT",
                        state: "n/a",
                        confirmType: "key",
                        abortReason: "reset",
                        note: "reset"
                    );
                }

                CsvEventLogger.I.LogEvent(
                    tool: "system",
                    mode: "None",
                    ev: "RESET",
                    state: "n/a",
                    confirmType: "key"
                );
            }

            CurrentMode = Mode.None;
            IsActive = false;
            _hold = 0f; _lost = 0f; _activeLost = 0f;
            _leaveAnnotateHold = 0f;

            _prevMode = CurrentMode;
            _prevActive = IsActive;
            return;
        }

        // 2) Global gate (slice committed) - only when phase gating is ON
        bool gateOk = true;
        if (phaseGatingEnabled)
        {
            gateOk = !requireSliceCommitted || (sliceDriver != null && sliceDriver.IsCommitted);
            if (Input.GetKey(forceAllowKey)) gateOk = true;

            if (CsvEventLogger.I != null && gateOk != _prevGateOk)
            {
                CsvEventLogger.I.LogEvent(
                    tool: "system",
                    mode: CurrentMode.ToString(),
                    ev: gateOk ? "GATE_OK" : "GATE_BLOCK",
                    state: "n/a",
                    note: requireSliceCommitted ? "requireSliceCommitted" : ""
                );
            }
            _prevGateOk = gateOk;

            if (!gateOk)
            {
                if (CsvEventLogger.I != null && CurrentMode != Mode.None)
                {
                    CsvEventLogger.I.LogEvent(
                        tool: "system",
                        mode: CurrentMode.ToString(),
                        ev: "MODE_EXIT",
                        state: "n/a",
                        abortReason: "gate_block"
                    );
                }

                CurrentMode = Mode.None;
                IsActive = false;
                _hold = 0f; _lost = 0f; _activeLost = 0f;
                _leaveAnnotateHold = 0f;

                _prevMode = CurrentMode;
                _prevActive = IsActive;
                return;
            }
        }

        // 3) Mode target (raw)
        Mode rawTarget = GestureToMode(_g);
        Mode target = rawTarget;

        // 4) Annotate ownership rule (ONLY when gating is ON)
        //    Ownership = "Annotate owns the interaction until user explicitly leaves or other mode is stable long enough"
        if (phaseGatingEnabled && annotateOwnershipLock && CurrentMode == Mode.Annotate)
        {
            // record "last good annotate" when we actually see annotate gesture
            if (string.Equals(_g, annotateGesture, StringComparison.OrdinalIgnoreCase))
                _annotateLastGoodTime = Time.time;

            bool stickyActive =
                IsActive ||
                (Time.time - _annotateLastGoodTime) <= annotateStickyActiveSeconds;

            // If we are in annotate and stickyActive is true, do NOT allow Rotate/Zoom switching due to mislabels
            if (stickyActive && (target == Mode.Rotate || target == Mode.Zoom))
            {
                // leaving annotate is controlled by dedicated hold + optional confirm
                if (requireConfirmToLeaveAnnotate && !ConfirmPressedThisFrame)
                {
                    target = Mode.None;
                }
                else
                {
                    // require stable hold of the "exit" gesture
                    _leaveAnnotateHold += Time.deltaTime;
                    if (_leaveAnnotateHold < leaveAnnotateHoldSeconds)
                        target = Mode.None; // not allowed yet
                }
            }
            else
            {
                // not trying to leave annotate => reset exit hold
                _leaveAnnotateHold = 0f;
            }
        }
        else
        {
            _leaveAnnotateHold = 0f;
        }

        // 5) Mode switching with hold
        if (target == Mode.None)
        {
            bool empty = string.IsNullOrEmpty(_g);
            _lost += empty ? Time.deltaTime * 0.25f : Time.deltaTime;

            if (_lost > switchGraceSeconds)
            {
                _hold = 0f;
                _lost = 0f;
            }
        }
        else
        {
            _lost = 0f;

            if (CurrentMode != target)
            {
                _hold += Time.deltaTime;

                if (_hold >= modeHoldSeconds)
                {
                    var old = CurrentMode;
                    CurrentMode = target;
                    _hold = 0f;
                    _activeLost = 0f;

                    if (CsvEventLogger.I != null)
                    {
                        if (old != Mode.None)
                        {
                            CsvEventLogger.I.LogEvent(
                                tool: "system",
                                mode: old.ToString(),
                                ev: "MODE_EXIT",
                                state: "n/a",
                                abortReason: "gesture_switch",
                                previewValue: $"from={old} to={target}"
                            );
                        }

                        CsvEventLogger.I.LogEvent(
                            tool: "system",
                            mode: CurrentMode.ToString(),
                            ev: "MODE_ENTER",
                            state: "n/a",
                            previewValue: $"gesture={_g}"
                        );
                    }

                    // when entering annotate, reset sticky timers
                    if (CurrentMode == Mode.Annotate)
                    {
                        _annotateLastGoodTime = Time.time; // assume good at enter
                        _leaveAnnotateHold = 0f;
                    }
                }
            }
            else
            {
                _hold = 0f;
            }
        }

        // 6) Active gating (MOST IMPORTANT PART)
        //    This is where your logs used to show ACTIVE_OFF and then mode switching.
        //    We modify Annotate behavior when gating ON: keep Active through short mislabels.
        bool matchesActive = GestureMatchesMode(_g, CurrentMode);

        if (CurrentMode == Mode.None)
        {
            IsActive = false;
            _activeLost = 0f;
        }
        else if (CurrentMode == Mode.Annotate && phaseGatingEnabled && annotateOwnershipLock)
        {
            // Annotate: sticky active
            if (matchesActive)
            {
                IsActive = true;
                _activeLost = 0f;
                _annotateLastGoodTime = Time.time;
            }
            else
            {
                // if gesture deviates, we DO NOT drop active immediately — sticky window protects
                bool withinSticky = (Time.time - _annotateLastGoodTime) <= annotateStickyActiveSeconds;

                if (withinSticky)
                {
                    IsActive = true;     // keep tool active
                    _activeLost = 0f;    // do not accumulate towards off
                }
                else
                {
                    // sticky expired => fall back to normal active grace logic
                    bool empty = string.IsNullOrEmpty(_g);
                    _activeLost += empty ? Time.deltaTime * 0.25f : Time.deltaTime;
                    if (_activeLost > activeGraceSeconds)
                        IsActive = false;
                }
            }
        }
        else
        {
            // default behavior for Rotate/Zoom or when gating OFF
            if (matchesActive)
            {
                IsActive = true;
                _activeLost = 0f;
            }
            else
            {
                bool empty = string.IsNullOrEmpty(_g);
                _activeLost += empty ? Time.deltaTime * 0.25f : Time.deltaTime;
                if (_activeLost > activeGraceSeconds)
                    IsActive = false;
            }
        }

        // 7) ACTIVE transition logs
        if (CsvEventLogger.I != null)
        {
            if (CurrentMode == _prevMode)
            {
                if (IsActive != _prevActive)
                {
                    if (IsActive && !_prevActive)
                    {
                        CsvEventLogger.I.LogEvent(
                            tool: "system",
                            mode: CurrentMode.ToString(),
                            ev: "ACTIVE_ON",
                            state: "n/a",
                            previewValue: $"g={_g}"
                        );
                    }
                    else if (!IsActive && _prevActive)
                    {
                        CsvEventLogger.I.LogEvent(
                            tool: "system",
                            mode: CurrentMode.ToString(),
                            ev: "ACTIVE_OFF",
                            state: "n/a",
                            abortReason: "lost_gesture",
                            previewValue: $"g={_g}"
                        );
                    }
                }
            }
            else
            {
                // mode changed => ACTIVE_OFF on prev mode = mode_switch
                if (_prevMode != Mode.None && _prevActive)
                {
                    CsvEventLogger.I.LogEvent(
                        tool: "system",
                        mode: _prevMode.ToString(),
                        ev: "ACTIVE_OFF",
                        state: "n/a",
                        abortReason: "mode_switch",
                        previewValue: $"to={CurrentMode}"
                    );
                }
            }
        }

        _prevMode = CurrentMode;
        _prevActive = IsActive;
    }

    Mode GestureToMode(string g)
    {
        if (string.IsNullOrEmpty(g)) return Mode.None;
        if (string.Equals(g, rotateGesture, StringComparison.OrdinalIgnoreCase)) return Mode.Rotate;
        if (string.Equals(g, zoomGesture, StringComparison.OrdinalIgnoreCase)) return Mode.Zoom;
        if (string.Equals(g, annotateGesture, StringComparison.OrdinalIgnoreCase)) return Mode.Annotate;
        return Mode.None;
    }

    bool GestureMatchesMode(string g, Mode m)
    {
        if (string.IsNullOrEmpty(g)) return false;
        switch (m)
        {
            case Mode.Rotate: return string.Equals(g, rotateGesture, StringComparison.OrdinalIgnoreCase);
            case Mode.Zoom: return string.Equals(g, zoomGesture, StringComparison.OrdinalIgnoreCase);
            case Mode.Annotate: return string.Equals(g, annotateGesture, StringComparison.OrdinalIgnoreCase);
            default: return false;
        }
    }

    string GetGesture()
    {
        string g = useRightHand ? handTracking.rightHandGesture : handTracking.leftHandGesture;
        return (g ?? "").Trim().ToLowerInvariant();
    }

    void OnGUI()
    {
        if (!onScreenDebug) return;

        string hint =
            CurrentMode == Mode.Rotate ? "Rotate: hold GRAB + move L/R" :
            CurrentMode == Mode.Zoom ? "Zoom: hold THUMBSDOWN + move Up/Down" :
            CurrentMode == Mode.Annotate ? "Annotate: hold ONEPOINTFORWARD" :
            "Hold gesture to pick mode (grab/thumbsdown/onepointforward).";

        GUI.Label(new Rect(12, 12, 1600, 24),
            $"[Mode] {CurrentMode} active={IsActive} g='{_g}' (R=None) gating={(phaseGatingEnabled ? "ON" : "OFF")} (G=toggle)");

        GUI.Label(new Rect(12, 34, 1600, 24), hint);
    }
}