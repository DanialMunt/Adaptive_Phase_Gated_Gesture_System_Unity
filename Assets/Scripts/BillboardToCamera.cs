using UnityEngine;

public class BillboardToCamera : MonoBehaviour
{
    public Camera cam;

    void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        Vector3 f = transform.position - cam.transform.position;
        if (f.sqrMagnitude > 1e-6f)
            transform.rotation = Quaternion.LookRotation(f.normalized, Vector3.up);
    }
}
