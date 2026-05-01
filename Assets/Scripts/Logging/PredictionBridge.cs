using UnityEngine;

[System.Serializable]
public class PredMsg { public string label; public float conf; public long ts; }

public class PredictionBridge : MonoBehaviour
{
    public TrialManager trialManager;
    public CsvLogger logger;

    public void ReceiveJson(string json)
    {
        try
        {
            var msg = JsonUtility.FromJson<PredMsg>(json);
            if (msg == null) { Debug.LogWarning("[Bridge] Null JSON? " + json); return; }
            if (logger) logger.Log("-", "-", msg.label, msg.conf, msg.ts, "recv");
            if (trialManager) trialManager.OnPrediction(msg.label, msg.conf, msg.ts);
            else Debug.LogWarning("[Bridge] TrialManager not assigned.");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Bridge] Parse error: {e.Message}  JSON: {json}");
        }
    }
}
