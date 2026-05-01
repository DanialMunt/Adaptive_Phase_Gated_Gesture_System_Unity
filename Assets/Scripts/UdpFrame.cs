using UnityEngine;
using SimpleJSON;

public class UdpFrame : MonoBehaviour
{
    public string label = "";
    public float conf = 0f;
    public float aperture = 0f;
    public float palmAngle = 0f;
    public long ts = 0;

    // NEW: fingertip coords
    public float tipX = 0.5f;
    public float tipY = 0.5f;

    public void UpdateFromJson(string json)
    {
        try
        {
            var node = JSON.Parse(json);
            if (node == null) return;

            label = (node["label"]?.Value ?? "").Trim().ToLowerInvariant();
            conf = node["conf"] != null ? node["conf"].AsFloat : 0f;
            aperture = node["aperture"] != null ? node["aperture"].AsFloat : 0f;
            palmAngle = node["palm_angle"] != null ? node["palm_angle"].AsFloat : 0f;
            ts = node["ts"] != null ? node["ts"].AsLong : 0;

            var tip = node["tip"];
            if (tip != null)
            {
                tipX = tip["x"] != null ? tip["x"].AsFloat : tipX;
                tipY = tip["y"] != null ? tip["y"].AsFloat : tipY;
            }

            CsvEventLogger.I?.UpdateModelFrame(ts, label, conf, aperture, palmAngle);
        }
        catch
        {
            // ignore bad json
        }
    }

}
