using System;
using UnityEngine;

public class SliceGestureDriver : MonoBehaviour
{
    [Header("Input")]
    public HandTracking handTracking;
    public bool useRightHand = true;

    [Header("Visual")]
    public SliceVisual visual;

    [Header("Gesture family (lowercase)")]
    public string[] sliceLabels = { "slice", "twopointforward", "scissor" };

    // Возьми жест, который НЕ является дефолтным/частым
    public string resetLabel = "openpalm";

    [Header("Arm / preview")]
    public float armHoldSeconds = 0.18f;      // сколько нужно суммарно удержать slice-family, чтобы войти в Preview
    public float armDecayPerSec = 1.0f;       // как быстро "тает" армирование при фликере (сек^-1)
    public float lostGraceSeconds = 0.30f;    // сколько терпим провалы метки в Preview (""/другое)

    [Header("Commit = movement + stop")]
    public float minStrokeMeters = 0.12f;     // сколько надо реально провести рукой
    public float stillSpeed = 0.03f;          // м/с считается "стоит"
    public float dwellSeconds = 0.20f;        // сколько держать "стоит" для commit

    [Header("Debug")]
    public bool onScreenDebug = true;
    public bool debugLogs = true;

    enum State { Idle, Preview, Committed }
    State _state = State.Idle;

    public bool IsCommitted => _state == State.Committed;


    float _armHold;     // накопленное "удержание" для arming
    float _lost;        // сколько времени метка не slice-family (в Preview)
    bool _seenSliceOnce;

    // motion
    Vector3 _prevPos;
    bool _havePrev;
    float _speed;       // м/с
    float _stroke;      // м
    float _still;       // сек

    string _g;

    void Update()
    {
        if (handTracking == null || visual == null) return;

        _g = GetGesture();
        bool isSlice = IsInFamily(_g, sliceLabels);

        // reset работает только если уже что-то произошло
        /* if (_state != State.Idle && IsLabel(_g, resetLabel))
         {
             if (debugLogs) Debug.Log($"[SliceDriver] RESET by '{_g}'");
             ResetAll();
             return;
         }*/

        if (Input.GetKeyDown(KeyCode.R))
        {
            ResetAll();
            return;
        }


        if (isSlice) _seenSliceOnce = true;

        // без handSphere мы не можем считать движение
        if (handTracking.handSphere == null)
        {
            if (_state != State.Committed)
                EnterIdle();
            return;
        }

        Vector3 pos = handTracking.handSphere.transform.position;
        UpdateMotion(pos);

        // sticky: после commit не закрываемся от потери жеста
        if (_state == State.Committed)
            return;

        // ---- IDLE: копим армирование, но с мягким спадом ----
        if (_state == State.Idle)
        {
            visual.SetPreview(false);

            if (!_seenSliceOnce) return;

            if (isSlice)
                _armHold += Time.deltaTime;
            else
                _armHold = Mathf.Max(0f, _armHold - Time.deltaTime * armDecayPerSec);

            if (_armHold >= armHoldSeconds)
            {
                if (debugLogs) Debug.Log("[SliceDriver] PREVIEW ON (armed)");
                EnterPreview();
            }
            return;
        }

        // ---- PREVIEW: копим stroke, коммитим только после движения+остановки ----
        if (_state == State.Preview)
        {
            // если метка упала — терпим немного (из-за твоего scissor/twopointforward фликера)
            if (isSlice)
            {
                _lost = 0f;
            }
            else
            {
                bool empty = string.IsNullOrEmpty(_g);
                _lost += empty ? Time.deltaTime * 0.25f : Time.deltaTime;

                if (_lost > lostGraceSeconds)
                {
                    if (debugLogs) Debug.Log($"[SliceDriver] LOST -> Idle (g='{_g}')");
                    EnterIdle();
                    return;
                }
            }

            // stroke копим только если реально двигается
            // (stroke уже растет внутри UpdateMotion через дистанцию)
            if (_stroke < minStrokeMeters)
            {
                _still = 0f;
                return;
            }

            // нужна остановка + dwell
            if (_speed <= stillSpeed)
                _still += Time.deltaTime;
            else
                _still = 0f;

            if (_still >= dwellSeconds)
            {
                if (debugLogs) Debug.Log($"[SliceDriver] COMMIT stroke={_stroke:F3} speed={_speed:F3}");
                visual.CommitOpen();
                _state = State.Committed;
                visual.SetPreview(false);
            }
        }
    }

    void EnterIdle()
    {
        _state = State.Idle;
        _armHold = 0f;
        _lost = 0f;
        _stroke = 0f;
        _still = 0f;
        _havePrev = false;
    }

    void EnterPreview()
    {
        _state = State.Preview;
        visual.SetPreview(true);
        _lost = 0f;
        _stroke = 0f;
        _still = 0f;
        _havePrev = false;
    }

    void ResetAll()
    {
        visual.ResetClosed();
        _state = State.Idle;
        _seenSliceOnce = false;
        _armHold = 0f;
        _lost = 0f;
        _stroke = 0f;
        _still = 0f;
        _havePrev = false;
    }

    void UpdateMotion(Vector3 pos)
    {
        if (!_havePrev)
        {
            _prevPos = pos;
            _havePrev = true;
            _speed = 0f;
            return;
        }

        Vector3 dp = pos - _prevPos;
        float d = dp.magnitude;
        _prevPos = pos;

        // speed
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        _speed = d / dt;

        // stroke: копим “пройденную дистанцию” всегда, но можно добавить порог, если надо
        _stroke += d;
    }

    string GetGesture()
    {
        string g = useRightHand ? handTracking.rightHandGesture : handTracking.leftHandGesture;
        return (g ?? "").Trim().ToLowerInvariant();
    }

    static bool IsLabel(string a, string b)
        => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
           string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static bool IsInFamily(string g, string[] family)
    {
        if (string.IsNullOrEmpty(g)) return false;
        for (int i = 0; i < family.Length; i++)
            if (string.Equals(g, family[i], StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    void OnGUI()
    {
        if (!onScreenDebug) return;
       /* GUI.Label(new Rect(12, 12, 1500, 24),
            $"[SliceDriver] state={_state} g='{_g}' armHold={_armHold:F2} stroke={_stroke:F3} speed={_speed:F3} still={_still:F2} lost={_lost:F2}");*/
    }
}
