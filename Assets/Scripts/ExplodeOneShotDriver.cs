using System;
using UnityEngine;

public class ExplodeOneShotDriver : MonoBehaviour
{
    public UdpFrame frame;
    public EngineExplodeVisual visual;

    public AnnotateInMode annotate; // optional, if you want to clear labels too

    [Header("Arm gesture labels (lowercase)")]
    public string[] armLabels = { "explode_arm", "pinch", "italian" };

    [Header("Thresholds")]
    public float minConf = 0.60f;
    public float openThreshold = 0.22f;  // aperture must exceed this to count as “spread”
    public float spikeDelta = 0.08f;     // aperture must increase by this since arm
    public int confirmK = 3;             // frames

    [Header("Timing")]
    public float armHoldSeconds = 0.18f;
    public float lostGraceSeconds = 0.25f;

    [Header("One-shot")]
    public bool exploded = false;
    public KeyCode resetKey = KeyCode.T; // separate reset just for explode

    public ToolModeManager modes; // drag ToolModeManager in Inspector
    public bool blockWhileAnyModeActive = true; // recommended = true

    float _armHold;
    float _lost;
    float _apAtArm;
    int _k;

    enum State { Idle, Armed, Committed }
    State _s = State.Idle;





    void Update()
    {
        if (frame == null || visual == null) return;

        // Block explode while any other tool is actively being used (prevents Zoom->Explode, Annotate->Explode etc.)
        if (blockWhileAnyModeActive && modes != null)
        {
            bool otherToolActive = modes.CurrentMode != ToolModeManager.Mode.None && modes.IsActive;
            if (otherToolActive)
            {
                // Optional: if Explode was in Armed state and suddenly blocked, abort cleanly
                if (_s == State.Armed)
                {
                    CsvEventLogger.I?.LogEvent(
                        tool: "explode",
                        mode: "Explode",
                        ev: "ABORT",
                        state: "Armed",
                        abortReason: "blocked_by_mode",
                        previewValue: $"mode={modes.CurrentMode}"
                    );
                    _s = State.Idle;
                    _armHold = 0f; _lost = 0f; _k = 0;
                }
                return;
            }
        }

        if (Input.GetKeyDown(resetKey))
        {

            CsvEventLogger.I?.LogEvent(
        tool: "explode",
        mode: "Explode",
        ev: "RESET",
        state: _s.ToString(),
        confirmType: "key"
    );

            exploded = false;
            _s = State.Idle;
            _armHold = 0f; _lost = 0f; _k = 0;
            visual.SetExploded(false);
            return;
        }

        if (exploded) return; // one-shot: ignore further gestures

        string g = frame.label;
        float conf = frame.conf;
        float ap = frame.aperture;

        bool isArm = conf >= minConf && IsInFamily(g, armLabels);

        if (_s == State.Idle)
        {
            if (isArm)
            {
                _armHold += Time.deltaTime;
                if (_armHold >= armHoldSeconds)
                {
                    _s = State.Armed;
                    _apAtArm = ap;
                    _k = 0;
                    _lost = 0f;

                    CsvEventLogger.I?.LogEvent(
    tool: "explode",
    mode: "Explode",
    ev: "ARM_ON",
    state: "Armed",
    previewValue: $"apAtArm={_apAtArm:F3}",
    note: $"hold={_armHold:F2}"
);
                }
            }
            else
            {
                _armHold = 0f;
            }
        }
        else if (_s == State.Armed)
        {
            // tolerate brief flicker
            if (isArm)
                _lost = 0f;
            else
            {
                bool empty = string.IsNullOrEmpty(g);
                _lost += empty ? Time.deltaTime * 0.25f : Time.deltaTime;
                if (_lost > lostGraceSeconds)
                {
                    CsvEventLogger.I?.LogEvent(
    tool: "explode",
    mode: "Explode",
    ev: "ABORT",
    state: "Armed",
    abortReason: "lost_arm",
    previewValue: $"lost={_lost:F2}"
);
                    _s = State.Idle;
                    _armHold = 0f;
                    _k = 0;
                    return;
                }
            }

            // confirm by aperture spike: “spread fingers”
            bool spike = (ap > openThreshold) && ((ap - _apAtArm) > spikeDelta);

            if (spike) _k++;
            else _k = 0;

            if (_k >= confirmK)
            {
                _s = State.Committed;
                exploded = true;
                visual.SetExploded(true);
                CsvEventLogger.I?.LogEvent(
    tool: "explode",
    mode: "Explode",
    ev: "COMMIT",
    state: "Committed",
    confirmType: "aperture_spike",
    successFlag: 1,
    previewValue: $"ap={ap:F3};apAtArm={_apAtArm:F3};d={(ap - _apAtArm):F3}"
);

            }
        }


    }

    static bool IsInFamily(string g, string[] family)
    {
        if (string.IsNullOrEmpty(g)) return false;
        for (int i = 0; i < family.Length; i++)
            if (string.Equals(g, family[i], StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public bool onScreenDebug = true;

    void OnGUI()
    {
        if (!onScreenDebug) return;
        string g = frame != null ? frame.label : "null";
        float ap = frame != null ? frame.aperture : -1f;
        float cf = frame != null ? frame.conf : -1f;

        GUI.Label(new Rect(12, 80, 1600, 22),
            $"[Explode] state={_s} exploded={exploded} g='{g}' conf={cf:F2} ap={ap:F3} armHold={_armHold:F2} k={_k} apAtArm={_apAtArm:F3}");
    }

}
