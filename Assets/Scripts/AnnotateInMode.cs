using System;
using UnityEngine;

public class AnnotateInMode : MonoBehaviour
{
    [Header("Refs")]
    public ToolModeManager modes;
    public HandTracking handTracking;      // for handSphere ray + to disable its line renderers
    public Camera cam;
    public Transform labelRoot;            // optional parent for hover label
    public LineRenderer line;              // our annotation ray renderer

    [Header("Raycast")]
    public float rayLength = 6f;
    public LayerMask rayMask = ~0;         // IMPORTANT: set in Inspector to EXCLUDE Hands/UI/etc
    public QueryTriggerInteraction triggerMode = QueryTriggerInteraction.Ignore;

    [Header("Ray Visual")]
    public float lineWidth = 0.010f;

    [Header("Smoothing (Ray + Label)")]
    [Range(0.01f, 1f)] public float originSmooth = 0.20f;
    [Range(0.01f, 1f)] public float dirSmooth = 0.20f;
    [Range(0.01f, 1f)] public float labelPosSmooth = 0.25f;

    [Header("Sticky Hover (anti-flicker)")]
    public float hoverEnterSeconds = 0.08f;   // must hold hit this long to lock
    public float hoverExitSeconds = 0.15f;    // keep label this long after losing hit

    [Header("Label")]
    public float hitOffset = 0.015f;
    public float labelCharSize = 0.040f;      // tune
    public float labelScale = 0.85f;
    public bool billboard = true;

    [Header("Label Background")]
    public bool backgroundEnabled = true;
    public float bgAlpha = 0.55f;
    public float bgPaddingX = 0.020f;
    public float bgPaddingY = 0.015f;

    [Header("Highlight (Emission)")]
    public bool glowEnabled = true;
    public Color glowColor = Color.white;
    public float glowIntensity = 2.5f;

    [Header("Placement (optional)")]
    public bool enablePlacement = false;       // OFF if you only want hover labels
    public bool placeOnConfirm = true;         // uses ToolModeManager confirm pulse (if you enable it)

    [Header("Debug")]
    public bool debugOnScreen = true;

    // smoothed ray
    Vector3 _oSm, _dSm;
    bool _haveSm;

    // sticky hover
    Collider _candidate;
    float _candidateTime;
    Collider _current;
    float _lostTime;

    // label objects
    GameObject _hoverGO;
    TextMesh _hoverText;
    GameObject _bgGO;
    Renderer _bgRenderer;
    BillboardToCamera _bb;
    Vector3 _labelPosSm;
    bool _haveLabelPos;

    // highlight
    Renderer _hoverRenderer;
    Material _hoverMat;

    // disable HandTracking rays
    LineRenderer[] _handLines;

    // active edge detection
    bool _prevActive;

    void Awake()
    {
        if (cam == null) cam = Camera.main;

        if (line != null)
        {
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.startWidth = lineWidth;
            line.endWidth = lineWidth;
            line.enabled = false;
        }

        CacheHandLines();
        CreateHoverLabel();
    }

    void CacheHandLines()
    {
        _handLines = null;
        if (handTracking == null) return;

        // disable EVERY LineRenderer the hand system owns (fixes "two rays" reliably)
        _handLines = handTracking.GetComponentsInChildren<LineRenderer>(true);
    }

    void CreateHoverLabel()
    {
        _hoverGO = new GameObject("HoverLabel");
        if (labelRoot != null) _hoverGO.transform.SetParent(labelRoot, worldPositionStays: true);

        _hoverText = _hoverGO.AddComponent<TextMesh>();
        _hoverText.text = "";
        _hoverText.characterSize = labelCharSize;
        _hoverText.anchor = TextAnchor.MiddleCenter;
        _hoverText.alignment = TextAlignment.Center;
        _hoverText.fontSize = 64;

        _hoverGO.transform.localScale = Vector3.one * labelScale;

        if (billboard)
        {
            _bb = _hoverGO.AddComponent<BillboardToCamera>();
            _bb.cam = cam;
        }

        if (backgroundEnabled)
        {
            _bgGO = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _bgGO.name = "LabelBG";
            Destroy(_bgGO.GetComponent<Collider>()); // never raycast this
            _bgGO.transform.SetParent(_hoverGO.transform, worldPositionStays: false);

            // Put BG slightly behind text (TextMesh renders at its origin)
            _bgGO.transform.localPosition = new Vector3(0f, 0f, 0.01f);
            _bgGO.transform.localRotation = Quaternion.identity;

            _bgRenderer = _bgGO.GetComponent<Renderer>();
            var mat = new Material(Shader.Find("Unlit/Color"));
            mat.color = new Color(0f, 0f, 0f, Mathf.Clamp01(bgAlpha));
            _bgRenderer.material = mat;
        }

        _hoverGO.SetActive(false);
    }

    void Update()
    {



        if (Input.GetKeyDown(KeyCode.L))
        {
            var all = FindObjectsOfType<LineRenderer>(true);
            Debug.Log($"[LR DUMP] count={all.Length}");
            foreach (var lr in all)
                Debug.Log($"[LR] enabled={lr.enabled} go={lr.gameObject.name} path={GetPath(lr.transform)}");
        }

        static string GetPath(Transform t)
        {
            string p = t.name;
            while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }


        if (modes == null || cam == null || line == null) return;

        bool active = modes.CurrentMode == ToolModeManager.Mode.Annotate && modes.IsActive;

        // log enter/exit of annotate tool usage
        if (CsvEventLogger.I != null && active != _prevActive)
        {
            CsvEventLogger.I.LogEvent(
                tool: "annotate",
                mode: modes.CurrentMode.ToString(),
                ev: active ? "ANNOTATE_ENTER" : "ANNOTATE_EXIT",
                state: active ? "Active" : "Inactive"
            );
        }
        _prevActive = active;

        // Ensure hand lines cached even if handTracking assigned later
        if (_handLines == null || _handLines.Length == 0) CacheHandLines();

        // Disable hand rays while annotating to avoid double rays
        SetHandLinesEnabled(!active);

        line.enabled = active;

        if (!active)
        {
            _haveSm = false;
            ResetSticky();
            SetHoverOff();
            CsvEventLogger.I?.MarkAnnotateHover(false);
            return;
        }

        // Build raw ray from handSphere (stable)
        if (!TryBuildRawRay(out Ray rawRay))
        {
            _haveSm = false;
            ResetSticky();
            SetHoverOff();
            line.SetPosition(0, Vector3.zero);
            line.SetPosition(1, Vector3.zero);
            return;
        }

        // smooth origin+dir
        if (!_haveSm)
        {
            _oSm = rawRay.origin;
            _dSm = rawRay.direction.normalized;
            _haveSm = true;
        }

        float aO = 1f - Mathf.Exp(-12f * Time.deltaTime); // 12 = strength
        float aD = 1f - Mathf.Exp(-12f * Time.deltaTime);

        _oSm = Vector3.Lerp(_oSm, rawRay.origin, aO);
        _dSm = Vector3.Slerp(_dSm, rawRay.direction.normalized, aD);
        /* _oSm = Vector3.Lerp(_oSm, rawRay.origin, originSmooth);
         _dSm = Vector3.Slerp(_dSm, rawRay.direction.normalized, dirSmooth);*/

        Ray ray = new Ray(_oSm, _dSm);

        bool hit = Physics.Raycast(ray, out RaycastHit rh, rayLength, rayMask, triggerMode);
        Vector3 end = hit ? rh.point : (_oSm + _dSm * rayLength);

        line.SetPosition(0, _oSm);
        line.SetPosition(1, end);

        // Sticky hover update
        UpdateSticky(hit ? rh.collider : null, hit ? rh : default);

        // sampled frame logging for plots
        CsvEventLogger.I?.MaybeLogFrame(
            mode: modes.CurrentMode.ToString(),
            tool: "annotate",
            state: "Active",
            previewValue: hit ? $"hit={GetNiceName(rh.collider.gameObject)}" : "hit=none"
        );

        // optional placement (OFF by default)
        if (enablePlacement && _current != null)
        {
            bool doPlace = false;

            if (placeOnConfirm)
            {
                // depends on ToolModeManager ConfirmPressedThisFrame implementation
                doPlace = modes.ConfirmPressedThisFrame;
            }

            if (doPlace)
            {
                CsvEventLogger.I?.LogEvent(
                    tool: "annotate",
                    mode: modes.CurrentMode.ToString(),
                    ev: "PLACE",
                    state: "Active",
                    confirmType: "gesture",
                    previewValue: $"part={GetNiceName(_current.gameObject)}"
                );
            }
        }
    }

    bool TryBuildRawRay(out Ray ray)
    {
        ray = default;
        if (handTracking == null || handTracking.handSphere == null) return false;

        Transform hs = handTracking.handSphere.transform;
        ray = new Ray(hs.position, hs.forward);
        return true;
    }

    void UpdateSticky(Collider hitCol, RaycastHit rh)
    {
        if (hitCol != null)
        {
            // same as current?
            if (_current != null && hitCol == _current)
            {
                _lostTime = 0f;
                UpdateHoverVisual(rh);
                return;
            }

            // candidate logic
            if (hitCol != _candidate)
            {
                _candidate = hitCol;
                _candidateTime = 0f;
            }
            else
            {
                _candidateTime += Time.deltaTime;
            }

            // lock after enter time
            if (_candidate != null && _candidateTime >= hoverEnterSeconds)
            {
                // switch current
                if (_current != _candidate)
                {
                    _current = _candidate;
                    _lostTime = 0f;

                    CsvEventLogger.I?.LogEvent(
                        tool: "annotate",
                        mode: modes.CurrentMode.ToString(),
                        ev: "HOVER_ON",
                        state: "Active",
                        previewValue: $"part={GetNiceName(_current.gameObject)}"
                    );
                    CsvEventLogger.I?.MarkAnnotateHover(true);

                }

                UpdateHoverVisual(rh);
            }
        }
        else
        {
            // no hit
            if (_current == null)
            {
                ResetSticky();
                SetHoverOff();
                return;
            }

            _lostTime += Time.deltaTime;
            if (_lostTime >= hoverExitSeconds)
            {
                CsvEventLogger.I?.LogEvent(
                    tool: "annotate",
                    mode: modes.CurrentMode.ToString(),
                    ev: "HOVER_OFF",
                    state: "Active",
                    abortReason: "lost_hit",
                    previewValue: $"part={GetNiceName(_current.gameObject)}"
                );
                CsvEventLogger.I?.MarkAnnotateHover(false);

                ResetSticky();
                SetHoverOff();
                return;
            }

            // keep showing label during grace, but don't update hitpoint (prevents flicker)
            // still keep billboard
            if (_bb != null) _bb.cam = cam;
        }
    }

    void UpdateHoverVisual(RaycastHit rh)
    {
        if (_hoverGO == null || _current == null) return;

        _hoverGO.SetActive(true);

        string niceName = GetNiceName(_current.gameObject);
        _hoverText.text = niceName;
        _hoverText.characterSize = labelCharSize;
        _hoverGO.transform.localScale = Vector3.one * labelScale;

        // smooth label position
        Vector3 pos = rh.point + rh.normal * hitOffset;
        if (!_haveLabelPos)
        {
            _labelPosSm = pos;
            _haveLabelPos = true;
        }
        _labelPosSm = Vector3.Lerp(_labelPosSm, pos, labelPosSmooth);
        _hoverGO.transform.position = _labelPosSm;
        Vector3 toCam = (cam.transform.position - _labelPosSm).normalized;
        _labelPosSm += toCam * 0.1f;
        if (_bb != null) _bb.cam = cam;

        // background sizing
        if (backgroundEnabled && _bgGO != null)
            ResizeBackground(niceName);
      
        // highlight only the LOCKED collider
        Highlight(_current);
    }

    void ResizeBackground(string text)
    {
        if (_bgGO == null) return;

        // simple heuristic: width based on length
        int L = Mathf.Clamp(text != null ? text.Length : 0, 1, 40);
        float w = 0.045f + 0.028f * L;   // bigger growth
        float h = 0.070f;

        w += bgPaddingX;
        h += bgPaddingY;

        _bgGO.transform.localScale = new Vector3(w, h, 1f);
    }

    void SetHoverOff()
    {
        if (_hoverGO != null) _hoverGO.SetActive(false);
        _haveLabelPos = false;
        Unhighlight();
    }

    void ResetSticky()
    {
        _candidate = null;
        _candidateTime = 0f;
        _current = null;
        _lostTime = 0f;
    }

    string GetNiceName(GameObject hitObj)
    {
        if (hitObj == null) return "null";

        var pl = hitObj.GetComponentInParent<PartLabel>();
        if (pl != null && !string.IsNullOrWhiteSpace(pl.displayName))
            return pl.displayName.Trim();

        return hitObj.name;
    }

    void Highlight(Collider col)
    {
        if (!glowEnabled) return;
        if (col == null) { Unhighlight(); return; }

        var r = col.GetComponentInParent<Renderer>();
        if (r == null) { Unhighlight(); return; }

        if (_hoverRenderer == r) return;

        Unhighlight();

        _hoverRenderer = r;
        _hoverMat = _hoverRenderer.material; // instance
        _hoverMat.EnableKeyword("_EMISSION");
        _hoverMat.SetColor("_EmissionColor", glowColor * glowIntensity);
    }

    void Unhighlight()
    {
        if (_hoverRenderer == null || _hoverMat == null)
        {
            _hoverRenderer = null;
            _hoverMat = null;
            return;
        }

        _hoverMat.SetColor("_EmissionColor", Color.black);
        _hoverRenderer = null;
        _hoverMat = null;
    }

    void SetHandLinesEnabled(bool enabled)
    {
        if (_handLines == null) return;
        for (int i = 0; i < _handLines.Length; i++)
        {
            if (_handLines[i] != null)
                _handLines[i].enabled = enabled;
        }
    }

    void OnGUI()
    {
        if (!debugOnScreen) return;

        string cur = _current != null ? GetNiceName(_current.gameObject) : "none";
        GUI.Label(new Rect(12, 156, 1600, 22),
            $"[Annotate] active={(_prevActive)} current={cur} cand={(_candidate != null ? _candidate.name : "none")} lost={_lostTime:F2}");
    }
}
