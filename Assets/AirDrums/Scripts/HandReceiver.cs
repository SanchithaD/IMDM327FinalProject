// Air Drums — HandReceiver
// Listens for palm positions that HandTracker/hand_tracker.py sends over UDP.
//
// Each packet is one webcam frame: "t;L,x,y;R,x,y"
// The listening happens on a background thread (so Unity never freezes waiting for
// the network). Every frame becomes one HandSample per hand, which AirDrums reads
// in Update. A hand that wasn't in the frame becomes a sample with tracked = false.

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace AirDrums
{
    public struct HandSample
    {
        public char side;      // 'L' or 'R'
        public bool tracked;   // false = this hand wasn't visible in this frame
        public float x, y;     // 0..1 across the webcam image, y measured up from the bottom
        public double time;    // when the webcam captured the frame (seconds)

        public float palmSize;
    }

    public class HandReceiver : MonoBehaviour
    {
        [Tooltip("Must match UNITY_PORT in hand_tracker.py")]
        public int port = 5065;

        public readonly ConcurrentQueue<HandSample> Samples = new ConcurrentQueue<HandSample>();

        UdpClient client;
        Thread thread;
        volatile bool running;

        void OnEnable()
        {
            try
            {
                client = new UdpClient(port);
            }
            catch (SocketException e)
            {
                Debug.LogError($"HandReceiver: couldn't listen on port {port} ({e.Message}). " +
                               "Is another copy of the project already running?");
                return;
            }
            running = true;
            thread = new Thread(Listen) { IsBackground = true };
            thread.Start();
        }

        void OnDisable()
        {
            running = false;
            client?.Close();   // unblocks Receive() so the thread can exit
            client = null;
            thread = null;
        }

        void Listen()
        {
            var from = new IPEndPoint(IPAddress.Any, 0);
            while (running)
            {
                try
                {
                    byte[] data = client.Receive(ref from);
                    Parse(Encoding.ASCII.GetString(data));
                }
                catch (SocketException) { }          // socket closed or a bad packet: keep going
                catch (ObjectDisposedException) { return; }
                catch (NullReferenceException) { return; }
            }
        }

        void Parse(string line)
        {
            string[] parts = line.Split(';');
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double t))
                return;

            bool sawLeft = false, sawRight = false;
            for (int i = 1; i < parts.Length; i++)
            {
                string[] f = parts[i].Split(',');
                if ((f.Length != 3 && f.Length != 4) || f[0].Length != 1) continue;
                float palm = 0f;
                if (f.Length == 4) float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out palm);
                if (!float.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)) continue;
                if (!float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)) continue;

                char side = f[0][0];
                if (side == 'L') sawLeft = true;
                else if (side == 'R') sawRight = true;
                else continue;

                Samples.Enqueue(new HandSample { side = side, tracked = true, x = x, y = y, time = t, palmSize = palm });
            }

            // Tell AirDrums which hands disappeared, so it doesn't measure speed across the gap.
            if (!sawLeft) Samples.Enqueue(new HandSample { side = 'L', tracked = false, time = t });
            if (!sawRight) Samples.Enqueue(new HandSample { side = 'R', tracked = false, time = t });
        }
    }
}
