using UnityEngine;

public class SliceVisual : MonoBehaviour
{
    [Header("Parts")]
    public Transform partA;          // Car_Front (или первая половина)
    public Transform partB;          // Car_Back  (или вторая половина)
    public GameObject engineInside;  // EngineInside (inactive by default)

    [Header("Motion")]
    public Vector3 splitAxisLocal = Vector3.right; // разъезд по X
    public float previewGap = 0.015f;              // 1.5 см
    public float commitGap = 0.25f;                // 25 см
    public float moveSeconds = 0.45f;

    [Header("Engine reveal")]
    public bool revealEngineOnCommit = true;
    public float engineScaleInSeconds = 0.35f;
    public Vector3 engineScaleFrom = new Vector3(0.85f, 0.85f, 0.85f);
    public Vector3 engineScaleTo = Vector3.one;
    public Vector3 engineEulerAddOnCommit = new Vector3(0f, 15f, 0f);

    enum Mode { Closed, Preview, Open }
    Mode _mode = Mode.Closed;

    Vector3 _aClosedLocal, _bClosedLocal;
    Quaternion _engineRot0;
    Vector3 _engineScale0;

    float _tMove;
    Vector3 _aFrom, _aTo, _bFrom, _bTo;

    float _tEngine;
    bool _engineAnimating;

    void Awake()
    {
        if (partA != null) _aClosedLocal = partA.localPosition;
        if (partB != null) _bClosedLocal = partB.localPosition;

        if (engineInside != null)
        {
            var t = engineInside.transform;
            _engineRot0 = t.localRotation;
            _engineScale0 = t.localScale;
            engineInside.SetActive(false);
        }
    }

    void Update()
    {
        // move halves
        if (_tMove < 1f)
        {
            _tMove += Time.deltaTime / Mathf.Max(0.01f, moveSeconds);
            float k = EaseOut(_tMove);

            if (partA != null) partA.localPosition = Vector3.Lerp(_aFrom, _aTo, k);
            if (partB != null) partB.localPosition = Vector3.Lerp(_bFrom, _bTo, k);
        }

        // engine reveal anim
        if (_engineAnimating && engineInside != null)
        {
            _tEngine += Time.deltaTime / Mathf.Max(0.01f, engineScaleInSeconds);
            float k = EaseOut(Mathf.Clamp01(_tEngine));

            var t = engineInside.transform;
            t.localScale = Vector3.Lerp(engineScaleFrom, engineScaleTo, k);

            if (_tEngine >= 1f)
                _engineAnimating = false;
        }
    }

    public void ResetClosed()
    {
        _mode = Mode.Closed;

        // snap targets to closed
        PrepareMove(_aClosedLocal, _bClosedLocal);

        if (engineInside != null)
        {
            engineInside.SetActive(false);
            var t = engineInside.transform;
            t.localRotation = _engineRot0;
            t.localScale = _engineScale0;
            _engineAnimating = false;
            _tEngine = 0f;
        }
    }

    public void SetPreview(bool on)
    {
        if (_mode == Mode.Open) return; // если уже commit, preview не нужен

        if (on)
        {
            _mode = Mode.Preview;
            ApplyGap(previewGap);
        }
        else
        {
            _mode = Mode.Closed;
            PrepareMove(_aClosedLocal, _bClosedLocal);
        }
    }

    public void CommitOpen()
    {
        _mode = Mode.Open;
        ApplyGap(commitGap);

        if (revealEngineOnCommit && engineInside != null)
        {
            engineInside.SetActive(true);

            // rotate + scale-in
            var t = engineInside.transform;
            t.localRotation = _engineRot0 * Quaternion.Euler(engineEulerAddOnCommit);
            t.localScale = engineScaleFrom;
            _tEngine = 0f;
            _engineAnimating = true;
        }
    }

    void ApplyGap(float gap)
    {
        Vector3 axis = splitAxisLocal.normalized;
        Vector3 delta = axis * (gap * 0.5f);

        Vector3 aTarget = _aClosedLocal - delta;
        Vector3 bTarget = _bClosedLocal + delta;

        PrepareMove(aTarget, bTarget);
    }

    void PrepareMove(Vector3 aTarget, Vector3 bTarget)
    {
        if (partA != null) _aFrom = partA.localPosition; else _aFrom = aTarget;
        if (partB != null) _bFrom = partB.localPosition; else _bFrom = bTarget;

        _aTo = aTarget;
        _bTo = bTarget;

        _tMove = 0f;
    }

    static float EaseOut(float x)
    {
        x = Mathf.Clamp01(x);
        return 1f - Mathf.Pow(1f - x, 3f);
    }

    [Header("Debug hotkeys")]
    public bool enableHotkeys = true;
    public KeyCode keyPreview = KeyCode.P;
    public KeyCode keyCommit = KeyCode.C;
    public KeyCode keyReset = KeyCode.X;

    void LateUpdate()
    {
        if (!enableHotkeys) return;

        if (Input.GetKeyDown(keyPreview))
            SetPreview(true);

        if (Input.GetKeyDown(keyCommit))
            CommitOpen();

        if (Input.GetKeyDown(keyReset))
            ResetClosed();
    }

}
