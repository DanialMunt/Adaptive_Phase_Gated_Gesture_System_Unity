using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using System.Collections.Generic;

public class UdpReceiver5053 : MonoBehaviour
{
    public PredictionBridge bridge;
    UdpClient client;
    Thread recvThread;
    volatile bool running;
    static readonly Queue<Action> queue = new();

    public bool logRawJson = false;
    public int logEveryN = 60; // раз в 60 сообщений
    int _cnt;

    void Start()
    {
        try
        {
            client = new UdpClient(5053);
            running = true;
            recvThread = new Thread(RecvLoop) { IsBackground = true };
            recvThread.Start();
            Debug.Log("[UDP5053] Listening on 127.0.0.1:5053");
        }
        catch (Exception e)
        {
            Debug.LogError("[UDP5053] Cannot bind: " + e.Message);
        }
    }

    void RecvLoop()
    {
        IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
        while (running)
        {
            try
            {
                var data = client.Receive(ref ep);
                var json = Encoding.UTF8.GetString(data);
                _cnt++;
                if (_cnt % logEveryN == 0)
                {
                    // Печатаем первые ~200 символов, чтобы видеть формат пакета
                    var head = json.Length > 200 ? json.Substring(0, 200) : json;
                    Debug.Log($"[UDP5053][RAW head] {head}");

                    // Быстрая проверка: есть ли "meta" и "calib_enabled"
                    bool hasMeta = json.Contains("\"meta\"");
                    bool hasCalib = json.Contains("\"calib_enabled\"");
                    bool hasLabel = json.Contains("\"label\"");
                    Debug.Log($"[UDP5053][FLAGS] hasLabel={hasLabel} hasMeta={hasMeta} hasCalibEnabled={hasCalib}");
                }

                lock (queue) queue.Enqueue(() =>
                {
                    var frame = GetComponent<UdpFrame>();
                    if (frame) frame.UpdateFromJson(json);

                    if (bridge) bridge.ReceiveJson(json);
                });

            }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { /* closing */ }
            catch (Exception e) { Debug.LogWarning("[UDP5053] " + e.Message); }
        }
    }

    void Update()
    {
        while (true)
        {
            Action a = null;
            lock (queue) { if (queue.Count > 0) a = queue.Dequeue(); }
            if (a == null) break;
            a();
        }
    }

    void OnDestroy()
    {
        running = false;
        try { client?.Close(); } catch { }
        if (recvThread != null && recvThread.IsAlive) recvThread.Abort();
    }
}
