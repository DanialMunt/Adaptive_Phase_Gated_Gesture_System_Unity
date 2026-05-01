using System;
using UnityEngine;
using UnityEngine.Events;

public class AlyxGrabInteractable : MonoBehaviour
{
    [Header("Events")]
    public UnityEvent onGrabStart;
    public UnityEvent onGrabEnd;

    [Header("Interactor wiring (set by HandTracking)")]
    public GameObject interactorObject;    // set by HandTracking when hovered
    public bool isHitByRaycast = false;    // set by HandTracking when hovered
    public float hoverFreshSeconds = 0.12f;

    [Header("Gesture labels (HandTracking lowercases labels)")]
    public string grabLabel = "grab";
    public string openLabel = "openpalm";

    [Header("Gate (debounce + grace)")]
    [Range(1, 12)] public int K_on = 4;        // frames to arm grab
    [Range(1, 12)] public int K_off = 3;       // frames to consider grab off
    [Range(0, 60)] public int holdGraceFrames = 25; // tolerate label dips while holding (~0.8s @30fps)

    [Header("Hold mode: start with rock-solid kinematic follow")]
    public bool useKinematicHold = true;

    [Header("Kinematic follow (position-only)")]
    [Range(0.01f, 1f)] public float followAlpha = 0.35f; // smoothing in FixedUpdate
    public Vector3 attachOffsetLocal = Vector3.zero;      // optional offset in hand local space

    [Header("Rotation handling while holding")]
    public bool freezeRotationWhileHolding = true; // recommended true
    public bool keepRotationWhileHolding = false;  // keep false for now (position-only)

    [Header("Diagnostics")]
    public bool logAttachSpam = true;     // will show if attach repeats
    public bool onScreenDebug = true;
    public bool drawGizmos = true;

    // runtime
    Rigidbody _rb;
    Collider _col;

    bool _holding;
    float _lastHoverTime;

    // gate state
    bool _wantGrab;
    int _onFrames;
    int _offFrames;

    // hold stability
    int _badHoldFrames;

    // attach geometry
    Vector3 _attachLocalOnObj;          // local point on object we grabbed
    Quaternion _attachRotOnObj;         // optional
    Vector3 _targetPos;                // smoothed hand target pos
    Quaternion _targetRot;             // smoothed hand rot
    Vector3 _smoothedPos;
    Quaternion _smoothedRot;
    GameObject _holdInteractor;
    Quaternion _holdRotation;
    bool _hasTarget;

    // saved rigidbody state
    bool _savedKinematic;
    bool _savedUseGravity;
    RigidbodyConstraints _savedConstraints;

#if UNITY_6000_0_OR_NEWER
    Vector3 GetLinearVelocity(Rigidbody r) => r.linearVelocity;
    void SetLinearVelocity(Rigidbody r, Vector3 v) => r.linearVelocity = v;
#else
    Vector3 GetLinearVelocity(Rigidbody r) => r.velocity;
    void SetLinearVelocity(Rigidbody r, Vector3 v) => r.velocity = v;
#endif

    void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _col = GetComponent<Collider>();
        if (_rb == null)
        {
            Debug.LogError($"[{name}] AlyxGrabInteractable requires a Rigidbody.");
            enabled = false;
            return;
        }
    }

    /// <summary>Called by HandTracking when ray hits this object.</summary>
    public void OnSelectedEntered()
    {
        _lastHoverTime = Time.time;
    }

    void Update()
    {
        // 1) Read gesture from HandTracking (label only for now)
        string gesture = ReadGestureLabel();
        bool isGrabNow = string.Equals(gesture, grabLabel, StringComparison.OrdinalIgnoreCase);
        bool isOpenNow = !string.IsNullOrEmpty(openLabel) &&
                         string.Equals(gesture, openLabel, StringComparison.OrdinalIgnoreCase);

        // 2) Update desired hand target pose (even if not holding)
        UpdateTargetPose();

        // 3) Gate: debounce into _wantGrab
        StepGate(isGrabNow);

        // 4) Holding logic (NO instant drop!)
        if (_holding)
        {
            if (isOpenNow)
            {
                Release("open");
                return;
            }

            // tolerate brief dips
            if (!isGrabNow) _badHoldFrames++;
            else _badHoldFrames = 0;

            if (_badHoldFrames > holdGraceFrames)
            {
                Release("lost_grab");
                return;
            }
        }
        else
        {
            // acquire only if gate wants grab AND we are actually hovered recently
            bool hovered = isHitByRaycast || (Time.time - _lastHoverTime) <= hoverFreshSeconds;
            if (_wantGrab && hovered && interactorObject != null)
            {
                Acquire();
            }
        }
    }

    void FixedUpdate()
    {
        if (!_holding) return;
        if (!_hasTarget) return;

        // position-only stable follow
        Vector3 desired = _smoothedPos - transform.TransformVector(_attachLocalOnObj);

        if (useKinematicHold)
        {
            // kinematic follow
            Vector3 next = Vector3.Lerp(_rb.position, desired, followAlpha);
            _rb.MovePosition(next);

            if (keepRotationWhileHolding)
            {
                Quaternion rNext = Quaternion.Slerp(_rb.rotation, _smoothedRot, followAlpha);
                _rb.MoveRotation(rNext);
            }
          
        }
        else
        {
            // If you later want PD/Joint, you can add here.
            // For now: keep stable kinematic hold first.
            Vector3 next = Vector3.Lerp(_rb.position, desired, followAlpha);
            _rb.MovePosition(next);
        }
    }

    // ----------------------------
    // Acquire / Release
    // ----------------------------
    void Acquire()
    {
        if (_holding) return;

        if (_col == null)
        {
            Debug.LogWarning($"[{name}] No collider found; grab point will be object center.");
        }

        // choose grab point closest to hand target
        Vector3 handPos = _targetPos;
        Vector3 grabPoint = (_col != null) ? _col.ClosestPoint(handPos) : transform.position;

        _attachLocalOnObj = transform.InverseTransformPoint(grabPoint);
        _attachRotOnObj = transform.rotation;

        // Save RB state
        _savedKinematic = _rb.isKinematic;
        _savedUseGravity = _rb.useGravity;
        _savedConstraints = _rb.constraints;

        // Make rock-solid hold
        if (useKinematicHold)
        {
            _rb.isKinematic = true;
            _rb.useGravity = false;

            if (freezeRotationWhileHolding)
                _rb.constraints = _savedConstraints | RigidbodyConstraints.FreezeRotation;

            // snap once to remove initial offset jitter
            Vector3 desired = _smoothedPos - transform.TransformVector(_attachLocalOnObj);
            _rb.position = desired;
            if (keepRotationWhileHolding) _rb.rotation = _smoothedRot;
            _holdRotation = _rb.rotation;
            SetLinearVelocity(_rb, Vector3.zero);
           // _rb.angularVelocity = Vector3.zero;
        }

        _holding = true;
        _holdInteractor = interactorObject;
        _badHoldFrames = 0;

        onGrabStart?.Invoke();

        if (logAttachSpam)
            Debug.Log($"[Grabber] ATTACHED mode=KinematicFollow kinematic={_rb.isKinematic} freezeRot={freezeRotationWhileHolding}");
    }

    void Release(string reason)
    {
        if (!_holding) return;

        // Restore RB state
        _rb.constraints = _savedConstraints;
        _rb.isKinematic = _savedKinematic;
        _rb.useGravity = _savedUseGravity;
        _holdInteractor = null;

        // On release: do NOT inject spin
        _rb.angularVelocity = Vector3.zero;

        // Optional: give a bit of carry velocity from hand smoothing
        // (small so it doesn't "shoot" away)
        Vector3 carry = (_smoothedPos - _rb.position) / Mathf.Max(Time.deltaTime, 1e-4f);
        if (carry.magnitude > 2.0f) carry = carry.normalized * 2.0f;
        SetLinearVelocity(_rb, carry);

        _holding = false;
        _wantGrab = false;
        _onFrames = 0;
        _offFrames = 0;
        _badHoldFrames = 0;

        onGrabEnd?.Invoke();

        if (logAttachSpam)
            Debug.Log($"[Grabber] RELEASE reason={reason}");
    }

    // ----------------------------
    // Gate
    // ----------------------------
    void StepGate(bool isGrabNow)
    {
        if (!_wantGrab)
        {
            if (isGrabNow)
            {
                _onFrames++;
                if (_onFrames >= K_on)
                {
                    _wantGrab = true;
                    _offFrames = 0;
                }
            }
            else
            {
                _onFrames = 0;
            }
        }
        else
        {
            // when not holding, allow gate to fall off with debounce
            if (!isGrabNow)
            {
                _offFrames++;
                if (_offFrames >= K_off && !_holding)
                {
                    _wantGrab = false;
                    _onFrames = 0;
                }
            }
            else
            {
                _offFrames = 0;
            }
        }
    }

    // ----------------------------
    // Hand target & smoothing
    // ----------------------------
    void UpdateTargetPose()
    {
        Transform anchor = GetHandAnchor();
        if (anchor == null) return;

        Vector3 rawPos = anchor.position + (anchor.rotation * attachOffsetLocal);
        Quaternion rawRot = anchor.rotation;

        _targetPos = rawPos;
        _targetRot = rawRot;

        if (!_hasTarget)
        {
            _smoothedPos = rawPos;
            _smoothedRot = rawRot;
            _hasTarget = true;
            return;
        }

        // simple exp smoothing in Update (fine)
        _smoothedPos = Vector3.Lerp(_smoothedPos, rawPos, 0.25f);
        _smoothedRot = Quaternion.Slerp(_smoothedRot, rawRot, 0.25f);
    }

    Transform GetHandAnchor()
    {
        if (interactorObject == null) return null;
        var ht = interactorObject.GetComponent<HandTracking>();
        if (ht != null && ht.handSphere != null) return ht.handSphere.transform;
        return interactorObject.transform;
    }

    string ReadGestureLabel()
    {
        GameObject src = _holding && _holdInteractor != null ? _holdInteractor : interactorObject;
        if (src == null) return "";

        var ht = src.GetComponent<HandTracking>();
        if (ht == null) return "";

        if (ht.hand == HandTracking.Hand.left) return ht.leftHandGesture;
        return ht.rightHandGesture;
    }


    // ----------------------------
    // Debug
    // ----------------------------
    void OnGUI()
    {
        if (!onScreenDebug) return;
        GUI.Label(new Rect(12, 12, 1100, 22),
            $"[{name}] holding={_holding} wantGrab={_wantGrab} on={_onFrames} off={_offFrames} badHold={_badHoldFrames} hoveredFresh={(Time.time - _lastHoverTime):F2}s");
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawSphere(_smoothedPos, 0.02f);
        if (_holding)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(_rb.worldCenterOfMass, _smoothedPos);
        }
    }
}
