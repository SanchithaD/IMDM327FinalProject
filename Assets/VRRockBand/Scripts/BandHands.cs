// VR Rock Band — IMDM 327 Final Project
// BandHands: one hand-tracking interface for three input sources.
//
//   XR Hands         - Meta Quest hand tracking (com.unity.xr.hands, already in the course project)
//   Python Webcam    - HandTracker/hand_tracker.py streams MediaPipe hands over UDP (works on Mac)
//   MediaPipe Webcam - the course's MediaPipeBodyTracker (Windows webcam plugin)
//   Mouse Simulation - for testing in the Editor without a webcam or headset
//
// Every source becomes the same thing: each hand's position in "player space" (meters, origin
// at chest height in front of the player, +x right, +y up), its velocity, and pinch state.
// The instrument gestures only read player space, so they work the same with any source.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VRRockBand
{
    public enum HandInputMode { Auto, XRHands, PythonWebcam, MediaPipeWebcam, MouseSimulation }

    public struct HandState
    {
        public bool tracked;
        public Vector3 local;      // player-space position (m)
        public Vector3 velocity;   // player-space velocity (m/s)
        public bool pinch;
        public Vector3 world;      // world position for visuals
    }

    public class BandHands : MonoBehaviour
    {
        public HandInputMode mode = HandInputMode.Auto;
        [Tooltip("Swap left/right if your webcam image is mirrored.")]
        public bool swapHands = false;

        [Header("Webcam / mouse mapping (meters)")]
        public float virtualWidth = 1.4f;
        public float virtualHeight = 1.05f;
        [Range(0f, 0.95f)] public float smoothing = 0.35f;

        [Header("Mouse simulation")]
        [Tooltip("W/S or scroll moves the simulated left hand up/down.")]
        public float simLeftHeight = -0.15f;

        [Tooltip("UDP port hand_tracker.py sends to.")]
        public int pythonTrackerPort = 5065;

        [HideInInspector] public Transform playerSpace;

        public HandState Left => left;
        public HandState Right => right;
        public HandInputMode ActiveSource { get; private set; } = HandInputMode.MouseSimulation;

        HandState left, right;
        Behaviour tracker;   // the course's MediaPipeBodyTracker, found by name so it stays optional
        PropertyInfo mpLeftTracked, mpRightTracked, mpLeftPos, mpRightPos, mpLeftPinch, mpRightPinch;
        float nextSearchTime;
        HandFilter leftFilter = new HandFilter(), rightFilter = new HandFilter();
        float lastWebcamHandTime = -10f;
        UdpHandReceiver udp;

        void OnEnable()
        {
            udp = new UdpHandReceiver();
            udp.Start(pythonTrackerPort);
        }

        void OnDisable()
        {
            udp?.Stop();
            udp = null;
        }

        public void Tick(float dt)
        {
            if (Time.time >= nextSearchTime) FindSources();
            HandInputMode next = ChooseSource();
            if (next != ActiveSource)
            {
                // Different sources live in different places: reset so the jump isn't read as a hit.
                leftFilter.Reset();
                rightFilter.Reset();
                ActiveSource = next;
            }

            switch (ActiveSource)
            {
                case HandInputMode.XRHands: ReadXR(); break;
                case HandInputMode.PythonWebcam: ReadPython(); break;
                case HandInputMode.MediaPipeWebcam: ReadMediaPipe(); break;
                default: ReadMouse(); break;
            }

            if (playerSpace != null && ActiveSource != HandInputMode.XRHands)
            {
                left.world = playerSpace.TransformPoint(left.local);
                right.world = playerSpace.TransformPoint(right.local);
            }
        }

        void FindSources()
        {
            nextSearchTime = Time.time + 1f;
            if (tracker == null) FindMediaPipe();
            if (!XRHandsBridge.Running) XRHandsBridge.FindRunningSubsystem();
        }

        HandInputMode ChooseSource()
        {
            if (mode != HandInputMode.Auto) return mode;
            if (XRHandsBridge.Running) return HandInputMode.XRHands;
            if (udp != null && udp.SecondsSincePacket < 1.5) return HandInputMode.PythonWebcam;
            if (tracker != null && tracker.isActiveAndEnabled)
            {
                if (MpBool(mpLeftTracked) || MpBool(mpRightTracked)) lastWebcamHandTime = Time.time;
                // Stay on the webcam briefly after hands drop out, instead of flickering to the mouse.
                if (Time.time - lastWebcamHandTime < 2f) return HandInputMode.MediaPipeWebcam;
            }
            return HandInputMode.MouseSimulation;
        }

        // ---------------- Meta Quest / OpenXR hands ----------------
        void ReadXR()
        {
            if (!XRHandsBridge.Running || playerSpace == null) { left.tracked = right.tracked = false; return; }
            // XR hand poses are relative to the XR Origin, which is the camera's parent (Camera Offset).
            Transform origin = Camera.main != null ? Camera.main.transform.parent : null;
            ReadXRHand(true, origin, ref left, leftFilter);
            ReadXRHand(false, origin, ref right, rightFilter);
        }

        void ReadXRHand(bool isLeft, Transform origin, ref HandState state, HandFilter filter)
        {
            if (!XRHandsBridge.TryGetHand(isLeft, out Vector3 palm, out bool pinch))
            {
                state.tracked = false;
                filter.Reset();
                return;
            }
            Vector3 world = origin != null ? origin.TransformPoint(palm) : palm;
            state.world = world;
            state.tracked = true;
            state.pinch = pinch;
            filter.Push(playerSpace.InverseTransformPoint(world), Time.time, smoothing, ref state);
        }

        // ---------------- Python MediaPipe tracker over UDP ----------------
        void ReadPython()
        {
            if (udp == null) { left.tracked = right.tracked = false; return; }
            udp.Read(out UdpHandReceiver.Hand l, out UdpHandReceiver.Hand r);
            if (swapHands) { var t = l; l = r; r = t; }
            // The script mirrors the image, so x already grows to the player's right: local.x = (x - 0.5) * width.
            ReadNormalized(l.tracked, new Vector3(1f - l.x, l.y, 0f), l.pinch, ref left, leftFilter);
            ReadNormalized(r.tracked, new Vector3(1f - r.x, r.y, 0f), r.pinch, ref right, rightFilter);
        }

        // ---------------- Course MediaPipe webcam tracker ----------------
        void ReadMediaPipe()
        {
            if (tracker == null) { left.tracked = right.tracked = false; return; }
            bool lt = MpBool(mpLeftTracked), rt = MpBool(mpRightTracked);
            Vector3 lp = MpVec(mpLeftPos), rp = MpVec(mpRightPos);
            bool lpin = MpBool(mpLeftPinch), rpin = MpBool(mpRightPinch);
            if (!swapHands)
            {
                ReadNormalized(lt, lp, lpin, ref left, leftFilter);
                ReadNormalized(rt, rp, rpin, ref right, rightFilter);
            }
            else
            {
                ReadNormalized(rt, rp, rpin, ref left, leftFilter);
                ReadNormalized(lt, lp, lpin, ref right, rightFilter);
            }
        }

        void FindMediaPipe()
        {
            Type t = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                t = asm.GetType("MediaPipeBodyTracker");
                if (t != null) break;
            }
            if (t == null) return;
            tracker = FindAnyObjectByType(t) as Behaviour;
            if (tracker == null) return;
            mpLeftTracked = t.GetProperty("LeftHandTracked");
            mpRightTracked = t.GetProperty("RightHandTracked");
            mpLeftPos = t.GetProperty("LeftHandPosition");
            mpRightPos = t.GetProperty("RightHandPosition");
            mpLeftPinch = t.GetProperty("LeftHandPinch");
            mpRightPinch = t.GetProperty("RightHandPinch");
        }

        bool MpBool(PropertyInfo p) => p != null && tracker != null && (bool)p.GetValue(tracker);
        Vector3 MpVec(PropertyInfo p) => p != null && tracker != null ? (Vector3)p.GetValue(tracker) : Vector3.zero;

        void ReadNormalized(bool tracked, Vector3 normalized, bool pinch, ref HandState state, HandFilter filter)
        {
            if (!tracked)
            {
                state.tracked = false;
                filter.Reset();
                return;
            }
            // Same mirroring as InteractiveBody.cs: (1 - x, 1 - y), so moving right moves right.
            Vector3 local = new Vector3((0.5f - normalized.x) * virtualWidth, (0.5f - normalized.y) * virtualHeight, 0f);
            state.tracked = true;
            state.pinch = pinch;
            filter.Push(local, Time.time, smoothing, ref state);
        }

        // ---------------- Mouse simulation ----------------
        // Right hand = mouse. Flick the mouse down to strike / strum. Left mouse button = right-hand pinch.
        // Left hand = parked at the left; W/S or scroll wheel raises/lowers it; Q = left pinch.
        // Hold Shift to move the LEFT hand with the mouse instead (to test two-handed drumming).
        void ReadMouse()
        {
            Vector2 mouse = BandInput.MousePosition;
            Vector2 view = new Vector2(mouse.x / Mathf.Max(1, Screen.width), mouse.y / Mathf.Max(1, Screen.height));
            Vector3 mouseLocal = new Vector3((view.x - 0.5f) * virtualWidth, (view.y - 0.5f) * virtualHeight, 0f);

            simLeftHeight += BandInput.ScrollY * 0.05f;
            if (BandInput.GetKey(KeyCode.W)) simLeftHeight += Time.deltaTime * 0.6f;
            if (BandInput.GetKey(KeyCode.S)) simLeftHeight -= Time.deltaTime * 0.6f;
            simLeftHeight = Mathf.Clamp(simLeftHeight, -virtualHeight * 0.5f, virtualHeight * 0.5f);

            bool shift = BandInput.GetKey(KeyCode.LeftShift) || BandInput.GetKey(KeyCode.RightShift);
            Vector3 leftLocal = shift ? mouseLocal : new Vector3(-0.42f, simLeftHeight, 0f);
            Vector3 rightLocal = shift ? (right.tracked ? right.local : new Vector3(0.3f, 0f, 0f)) : mouseLocal;

            left.tracked = right.tracked = true;
            left.pinch = BandInput.GetKey(KeyCode.Q) || (shift && BandInput.MouseHeld);
            right.pinch = !shift && BandInput.MouseHeld;
            leftFilter.Push(leftLocal, Time.time, 0.2f, ref left);
            rightFilter.Push(rightLocal, Time.time, 0.2f, ref right);
            if (!shift) simLeftHeight = left.local.y;
        }

        /// Smooths positions and computes velocity only when a NEW sample arrives
        /// (MediaPipe updates ~30 fps while Unity renders at 60-90 fps).
        sealed class HandFilter
        {
            bool has;
            Vector3 lastRaw, smoothPos, vel;
            float lastTime;

            public void Reset() { has = false; vel = Vector3.zero; }

            public void Push(Vector3 raw, float time, float smoothing, ref HandState state)
            {
                if (!has)
                {
                    has = true;
                    lastRaw = smoothPos = raw;
                    lastTime = time;
                    vel = Vector3.zero;
                }
                else if ((raw - lastRaw).sqrMagnitude > 1e-8f)
                {
                    float dt = Mathf.Max(time - lastTime, 1f / 120f);
                    Vector3 newPos = Vector3.Lerp(raw, smoothPos, smoothing);
                    Vector3 instant = (newPos - smoothPos) / dt;
                    vel = Vector3.Lerp(instant, vel, smoothing * 0.5f);
                    smoothPos = newPos;
                    lastRaw = raw;
                    lastTime = time;
                }
                else if (time - lastTime > 0.12f)
                {
                    vel = Vector3.Lerp(vel, Vector3.zero, 0.3f); // hand stopped
                }
                state.local = smoothPos;
                state.velocity = vel;
            }
        }
    }

    /// Reads Meta Quest / OpenXR hands from com.unity.xr.hands through reflection, so this
    /// project compiles even when the XR Hands package is not installed (then XR is just skipped).
    static class XRHandsBridge
    {
        static bool initialized, unavailable;
        static object subsystem;
        static PropertyInfo runningProp, leftProp, rightProp, isTrackedProp;
        static MethodInfo getJoint, tryGetPose, getSubsystems;
        static object palmId, thumbId, indexId;
        static IList buffer;
        static readonly object[] jointArgs = new object[1];
        static readonly object[] poseArgs = new object[1];

        public static bool Running
        {
            get
            {
                if (subsystem == null) return false;
                try { return (bool)runningProp.GetValue(subsystem); }
                catch { subsystem = null; return false; }
            }
        }

        static bool Init()
        {
            if (initialized) return !unavailable;
            initialized = true;
            try
            {
                Type subsystemType = null;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    subsystemType = asm.GetType("UnityEngine.XR.Hands.XRHandSubsystem");
                    if (subsystemType != null) break;
                }
                if (subsystemType == null) { unavailable = true; return false; }

                Assembly hands = subsystemType.Assembly;
                Type handType = hands.GetType("UnityEngine.XR.Hands.XRHand");
                Type jointType = hands.GetType("UnityEngine.XR.Hands.XRHandJoint");
                Type jointIdType = hands.GetType("UnityEngine.XR.Hands.XRHandJointID");
                runningProp = subsystemType.GetProperty("running");
                leftProp = subsystemType.GetProperty("leftHand");
                rightProp = subsystemType.GetProperty("rightHand");
                isTrackedProp = handType.GetProperty("isTracked");
                getJoint = handType.GetMethod("GetJoint", new[] { jointIdType });
                tryGetPose = jointType.GetMethod("TryGetPose", new[] { typeof(Pose).MakeByRefType() });
                palmId = Enum.Parse(jointIdType, "Palm");
                thumbId = Enum.Parse(jointIdType, "ThumbTip");
                indexId = Enum.Parse(jointIdType, "IndexTip");

                foreach (MethodInfo m in typeof(SubsystemManager).GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name == "GetSubsystems" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
                    {
                        getSubsystems = m.MakeGenericMethod(subsystemType);
                        break;
                    }
                }
                buffer = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(subsystemType));
                unavailable = runningProp == null || leftProp == null || isTrackedProp == null ||
                              getJoint == null || tryGetPose == null || getSubsystems == null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("VR Rock Band: XR Hands not usable, skipping headset hand tracking. " + e.Message);
                unavailable = true;
            }
            return !unavailable;
        }

        public static void FindRunningSubsystem()
        {
            subsystem = null;
            if (!Init()) return;
            try
            {
                buffer.Clear();
                getSubsystems.Invoke(null, new object[] { buffer });
                foreach (object s in buffer)
                {
                    if ((bool)runningProp.GetValue(s)) { subsystem = s; return; }
                }
            }
            catch { subsystem = null; }
        }

        static bool JointPose(object hand, object jointId, out Vector3 position)
        {
            position = Vector3.zero;
            jointArgs[0] = jointId;
            object joint = getJoint.Invoke(hand, jointArgs);
            poseArgs[0] = null;
            if (!(bool)tryGetPose.Invoke(joint, poseArgs)) return false;
            position = ((Pose)poseArgs[0]).position;
            return true;
        }

        public static bool TryGetHand(bool left, out Vector3 palm, out bool pinch)
        {
            palm = Vector3.zero;
            pinch = false;
            if (subsystem == null) return false;
            try
            {
                object hand = (left ? leftProp : rightProp).GetValue(subsystem);
                if (!(bool)isTrackedProp.GetValue(hand)) return false;
                if (!JointPose(hand, palmId, out palm)) return false;
                if (JointPose(hand, thumbId, out Vector3 thumb) && JointPose(hand, indexId, out Vector3 index))
                    pinch = Vector3.Distance(thumb, index) < 0.025f;
                return true;
            }
            catch { return false; }
        }
    }

    /// Background UDP listener for hand_tracker.py. Messages look like
    /// "VRB1|L,0.4120,0.5530,0|R,0.6400,0.4800,1"  (side, x, y normalized in a mirrored image, pinch).
    public sealed class UdpHandReceiver
    {
        public struct Hand { public bool tracked; public float x, y; public bool pinch; }

        readonly object gate = new object();
        System.Net.Sockets.UdpClient client;
        System.Threading.Thread thread;
        volatile bool running;
        Hand left, right;
        long lastPacketTicks;

        public double SecondsSincePacket
        {
            get
            {
                long t = System.Threading.Interlocked.Read(ref lastPacketTicks);
                return t == 0 ? double.MaxValue : (DateTime.UtcNow.Ticks - t) / (double)TimeSpan.TicksPerSecond;
            }
        }

        public void Start(int port)
        {
            try
            {
                client = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));
                running = true;
                thread = new System.Threading.Thread(Loop) { IsBackground = true, Name = "VRRockBand UDP hands" };
                thread.Start();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"VR Rock Band: could not listen for hand_tracker.py on port {port}: {e.Message}");
            }
        }

        public void Stop()
        {
            running = false;
            try { client?.Close(); } catch { }
            client = null;
        }

        void Loop()
        {
            var from = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
            while (running)
            {
                try
                {
                    byte[] data = client.Receive(ref from);
                    Parse(System.Text.Encoding.ASCII.GetString(data));
                }
                catch (Exception)
                {
                    if (!running) return;
                }
            }
        }

        public void Parse(string message)
        {
            string[] parts = message.Split('|');
            if (parts.Length == 0 || parts[0] != "VRB1") return;
            Hand l = default, r = default;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 1; i < parts.Length; i++)
            {
                string[] f = parts[i].Split(',');
                if (f.Length < 4) continue;
                var h = new Hand
                {
                    tracked = true,
                    x = float.Parse(f[1], inv),
                    y = float.Parse(f[2], inv),
                    pinch = f[3] == "1"
                };
                if (f[0] == "L") l = h; else r = h;
            }
            lock (gate) { left = l; right = r; }
            System.Threading.Interlocked.Exchange(ref lastPacketTicks, DateTime.UtcNow.Ticks);
        }

        public void Read(out Hand l, out Hand r)
        {
            lock (gate) { l = left; r = right; }
        }
    }
}
