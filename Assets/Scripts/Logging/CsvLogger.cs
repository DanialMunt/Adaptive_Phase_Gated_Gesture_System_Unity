using System.Globalization;
using System.IO;
using UnityEngine;

public class CsvLogger : MonoBehaviour
{
    private StreamWriter sw;
    private string path;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
 
    void Awake()
    {
        var stamp = System.DateTime.Now.ToString("yyyyMMdd_HHmmss");
        path = Path.Combine(Application.persistentDataPath, $"log_{stamp}.csv");
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        sw = new StreamWriter(path);
        // header
        sw.WriteLine("ts_unity_ms,trial_id,target_label,pred_label,conf,model_ts_ms,latency_ms,event");
        sw.Flush();
        Debug.Log($"[CsvLogger] Logging to: {path}  (persistentDataPath={Application.persistentDataPath})");
    }

    public void Log(string trialId, string target, string pred, float conf, long modelTs, string evt)
    {
        long tsUnity = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long latency = (modelTs > 0) ? (tsUnity - modelTs) : -1;

        // Force dot-decimal for floats and avoid commas inside fields by quoting text fields
        string line =
            tsUnity.ToString(Inv) + "," +
            $"\"{trialId}\"" + "," +
            $"\"{target}\"" + "," +
            $"\"{pred}\"" + "," +
            conf.ToString("0.0000", Inv) + "," +
            modelTs.ToString(Inv) + "," +
            latency.ToString(Inv) + "," +
            evt;

        sw.WriteLine(line);
        sw.Flush();
    }

    void OnDestroy() { sw?.Dispose(); }
}
