using UnityEngine;
using System;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Threading;

public class UDPReceive : MonoBehaviour
{

    Thread receiveThread;
    UdpClient client; 
    public int port = 5052;
    public bool startRecieving = true;
    public bool printToConsole = false;
    public string data;

    private int _cnt5052 = 0;

    public void Start()
    {

        receiveThread = new Thread(
            new ThreadStart(ReceiveData));
        receiveThread.IsBackground = true;
        receiveThread.Start();
    }


    // receive thread
    private void ReceiveData()
    {

        client = new UdpClient(port);
        while (startRecieving)
        {

            try
            {
                IPEndPoint anyIP = new IPEndPoint(IPAddress.Any, 0);
                byte[] dataByte = client.Receive(ref anyIP);
                data = Encoding.UTF8.GetString(dataByte);
        
                _cnt5052++;

                if (printToConsole && (_cnt5052 % 60 == 0))
                {
                    var head = data.Length > 200 ? data.Substring(0, 200) : data;
                    Debug.Log($"[UDP5052][RAW head] {head}");

                    bool hasLeft = data.Contains("\"left\"");
                    bool hasRight = data.Contains("\"right\"");
                    bool hasLmList = data.Contains("lmList");
                    bool hasLabel = data.Contains("\"label\"");
                    Debug.Log($"[UDP5052][FLAGS] hasLeft={hasLeft} hasRight={hasRight} hasLmList={hasLmList} hasLabelField={hasLabel}");
                }

            }
            catch (Exception err)
            {
                print(err.ToString());
            }
        }
    }

}
